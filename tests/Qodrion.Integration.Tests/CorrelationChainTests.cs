extern alias ApiAsm;
extern alias WorkerAsm;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using ApiAudit = ApiAsm::Qodrion.Api.Audit;
using ApiData = ApiAsm::Qodrion.Api.Data;
using ApiEntities = ApiAsm::Qodrion.Api.Data.Entities;
using ApiMessaging = ApiAsm::Qodrion.Api.Messaging;
using ApiObs = ApiAsm::Qodrion.Api.Observability;
using WorkerAnalyzers = WorkerAsm::Qodrion.Worker.Analyzers;
using WorkerBuildTest = WorkerAsm::Qodrion.Worker.BuildTest;
using WorkerGit = WorkerAsm::Qodrion.Worker.Git;
using WorkerIsolation = WorkerAsm::Qodrion.Worker.Isolation;
using WorkerMessaging = WorkerAsm::Qodrion.Worker.Messaging;

namespace Qodrion.Integration.Tests;

/// <summary>
/// QODR-0178 kabul ölçütü — "bir isteğin API→Worker→API yolculuğu tek korelasyon kimliğiyle loglarda izlenir". GERÇEK RabbitMQ'ya karşı, üretimdeki
/// sınıflarla: API'nin outbox yayıncısı (isteğin korelasyon kimliğini satıra yazar) → outbox dispatcher (başlığa koyar) → Worker ScanWorker (scope'a alır,
/// sonuç mesajına taşır) → API ScanResultConsumer (scope'a alır). Her halkanın logu AYNI kimlikle bulunabilir olmalı.
/// </summary>
[Collection(RabbitMqCollection.Name)]
public class CorrelationChainTests
{
    private sealed class NoAgent : WorkerMessaging.IWindowsAgentBuildPublisher
    {
        public Task PublishAsync(WorkerMessaging.WindowsAgentBuildRequested message, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOsv : WorkerAnalyzers.IOsvVulnerabilityClient
    {
        public Task<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>> QueryVulnerabilitiesAsync(
            IReadOnlyCollection<(string PackageId, string Version)> packages, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>>(
                new Dictionary<(string PackageId, string Version), IReadOnlyList<string>>());
    }

    private static string SupportedProjectWithASecret()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-chain-").FullName;
        File.WriteAllText(Path.Combine(dir, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "Secrets.cs"), "class Secrets { string k = \"AKIAIOSFODNN7EXAMPLF\"; }\n");
        return dir;
    }

    private static async Task<T> RunningAsync<T>(IEnumerable<BackgroundService> services, Func<Task<T>> body)
    {
        var started = new List<BackgroundService>();
        try
        {
            foreach (var service in services)
            {
                await service.StartAsync(CancellationToken.None);
                started.Add(service);
            }

            return await body();
        }
        finally
        {
            foreach (var service in started)
            {
                await service.StopAsync(CancellationToken.None);
            }
        }
    }

    [RabbitMqFact]
    public async Task OneRequest_IsTraceableWithOneCorrelationId_FromTheApiThroughTheWorkerBackToTheApi()
    {
        await RabbitMqTestSupport.PurgeAsync(ApiMessaging.RabbitMqOptions.ScanRequestedQueue, ApiMessaging.RabbitMqOptions.ScanCompletedQueue);
        var projectDir = SupportedProjectWithASecret();
        var correlationId = "req-" + Guid.NewGuid().ToString("N")[..16];
        var brokerApi = Options.Create(new ApiMessaging.RabbitMqOptions
        {
            Host = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, Username = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        });
        var brokerWorker = Options.Create(new WorkerMessaging.RabbitMqOptions
        {
            Host = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, Username = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        });

        // ---- API: veritabanı + veri koruma + günlükler
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApiData.QodrionDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<ApiAudit.IAuditLogger, ApiAudit.AuditLogger>();
        services.AddDataProtection().SetApplicationName("qodrion-chain-tests");
        await using var provider = services.BuildServiceProvider();

        var tenant = new ApiEntities.Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new ApiEntities.Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ApiEntities.ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ApiEntities.ScanStatus.Queued };
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApiData.QodrionDbContext>();
            db.AddRange(tenant, project, scanRun);
            await db.SaveChangesAsync();
        }

        var dispatcherLog = new CapturingLogger<ApiMessaging.OutboxDispatcher>();
        var workerLog = new CapturingLogger<WorkerAsm::Qodrion.Worker.ScanWorker>();
        var consumerLog = new CapturingLogger<ApiMessaging.ScanResultConsumer>();

        var dispatcher = new ApiMessaging.OutboxDispatcher(
            provider.GetRequiredService<IServiceScopeFactory>(), brokerApi, Options.Create(new ApiMessaging.OutboxOptions { PollSeconds = 1 }),
            new ApiMessaging.OutboxSignal(), dispatcherLog);
        var worker = new WorkerAsm::Qodrion.Worker.ScanWorker(
            brokerWorker, Options.Create(new WorkerAnalyzers.CveLookupOptions { Enabled = false }), new NoOsv(), new NoAgent(),
            new StubGit(), new WorkerBuildTest.BuildTestRunner(new WorkerBuildTest.ProcessExecutor(), Options.Create(new WorkerBuildTest.BuildTestOptions()),
                new CapturingLogger<WorkerBuildTest.BuildTestRunner>()),
            new WorkerIsolation.InProcessAnalyzerExecutor(), workerLog);
        var consumer = new ApiMessaging.ScanResultConsumer(brokerApi, provider.GetRequiredService<IServiceScopeFactory>(), consumerLog);

        try
        {
            // ---- "HTTP isteği": korelasyon kimliği middleware'i HttpContext.Items'a koymuştur; yayıncı bunu outbox satırına yazar.
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            accessor.HttpContext!.Items[ApiObs.CorrelationId.ItemKey] = correlationId;
            using (var scope = provider.CreateScope())
            {
                var publisher = new ApiMessaging.OutboxPublisher(
                    scope.ServiceProvider.GetRequiredService<ApiData.QodrionDbContext>(), provider.GetRequiredService<IDataProtectionProvider>(),
                    new ApiMessaging.OutboxSignal(), httpContextAccessor: accessor);
                await publisher.PublishAsync(new ApiMessaging.ScanRequested(scanRun.Id, project.Id, projectDir, []));
            }

            var completed = await RunningAsync<bool>([dispatcher, worker, consumer], async () =>
                await RabbitMqTestSupport.WaitUntilAsync(async () =>
                {
                    using var scope = provider.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<ApiData.QodrionDbContext>();
                    return (await db.ScanRuns.FindAsync(scanRun.Id))!.Status == ApiEntities.ScanStatus.Completed;
                }, TimeSpan.FromSeconds(60)));

            Assert.True(completed, "Tarama API→Worker→API zincirini tamamlayıp ScanRun'ı Completed yapmalıydı.");

            // ---- Zincirin HER halkası aynı kimlikle bulunur
            Assert.True(workerLog.HasCorrelationScope("Scan tamamlandı", correlationId), "Worker logu korelasyon kimliğiyle işaretli olmalı.");
            Assert.True(consumerLog.HasCorrelationScope("Scan sonucu işlendi", correlationId), "API sonuç tüketicisinin logu AYNI kimlikle işaretli olmalı.");

            // Sonuç sahiden işlendi (zincir yalnızca log değil, veri de taşıdı).
            using var verify = provider.CreateScope();
            var verifyDb = verify.ServiceProvider.GetRequiredService<ApiData.QodrionDbContext>();
            Assert.True(await verifyDb.Findings.AnyAsync(f => f.ScanRunId == scanRun.Id && f.RuleId == "QD-DOTNET-SEC-001"));
            Assert.Equal(0, await verifyDb.OutboxMessages.CountAsync()); // outbox teslim edilip silindi
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    private sealed class StubGit : WorkerGit.IGitCloneExecutor
    {
        public Task<string> CloneAsync(string authenticatedUrl, string? gitRef, TimeSpan timeout, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("clone beklenmiyordu");
    }

    [RabbitMqFact]
    public async Task TwoConcurrentRequests_KeepTheirOwnCorrelationIds_NeverMixing()
    {
        await RabbitMqTestSupport.PurgeAsync(ApiMessaging.RabbitMqOptions.ScanRequestedQueue, ApiMessaging.RabbitMqOptions.ScanCompletedQueue);
        var dirA = SupportedProjectWithASecret();
        var dirB = SupportedProjectWithASecret();
        var idA = "req-A-" + Guid.NewGuid().ToString("N")[..8];
        var idB = "req-B-" + Guid.NewGuid().ToString("N")[..8];
        var scanA = Guid.NewGuid();
        var scanB = Guid.NewGuid();
        var brokerWorker = Options.Create(new WorkerMessaging.RabbitMqOptions
        {
            Host = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, Username = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        });
        var workerLog = new CapturingLogger<WorkerAsm::Qodrion.Worker.ScanWorker>();
        var worker = new WorkerAsm::Qodrion.Worker.ScanWorker(
            brokerWorker, Options.Create(new WorkerAnalyzers.CveLookupOptions { Enabled = false }), new NoOsv(), new NoAgent(), new StubGit(),
            new WorkerBuildTest.BuildTestRunner(new WorkerBuildTest.ProcessExecutor(), Options.Create(new WorkerBuildTest.BuildTestOptions()),
                new CapturingLogger<WorkerBuildTest.BuildTestRunner>()),
            new WorkerIsolation.InProcessAnalyzerExecutor(), workerLog);
        try
        {
            var deliveries = await RunningAsync([worker], async () =>
            {
                await RabbitMqTestSupport.PublishWithHeadersAsync(ApiMessaging.RabbitMqOptions.ScanRequestedQueue,
                    new ApiMessaging.ScanRequested(scanA, Guid.NewGuid(), dirA, []), new Dictionary<string, object?> { ["x-correlation-id"] = idA });
                await RabbitMqTestSupport.PublishWithHeadersAsync(ApiMessaging.RabbitMqOptions.ScanRequestedQueue,
                    new ApiMessaging.ScanRequested(scanB, Guid.NewGuid(), dirB, []), new Dictionary<string, object?> { ["x-correlation-id"] = idB });
                var a = await RabbitMqTestSupport.WaitForDeliveryAsync<ApiMessaging.ScanCompleted>(ApiMessaging.RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == scanA);
                var b = await RabbitMqTestSupport.WaitForDeliveryAsync<ApiMessaging.ScanCompleted>(ApiMessaging.RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == scanB);
                return (a, b);
            });

            Assert.Equal(idA, deliveries.a!.Value.Headers["x-correlation-id"]);
            Assert.Equal(idB, deliveries.b!.Value.Headers["x-correlation-id"]);
        }
        finally
        {
            Directory.Delete(dirA, recursive: true);
            Directory.Delete(dirB, recursive: true);
        }
    }
}
