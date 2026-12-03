using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Remediation;
using Qodrion.Tests.Shared;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0159 — Api'nin RabbitMQ'ya bağlı consumer ve publisher'larının GERÇEK
/// bir broker'a karşı testleri. Consumer'lar, InMemory DB'li küçük bir DI
/// kapsayıcısıyla (WebApplicationFactory değil) kurulur; böylece uygulamanın
/// kendi arka plan servisleri araya girmez. Broker yoksa atlanır.
/// </summary>
[Collection(RabbitMqCollection.Name)]
public class RabbitMqApiIntegrationTests
{
    private static IOptions<RabbitMqOptions> BrokerOptions() => Options.Create(new RabbitMqOptions
    {
        Host = RabbitMqTestSupport.Host,
        Port = RabbitMqTestSupport.Port,
        Username = RabbitMqTestSupport.Username,
        Password = RabbitMqTestSupport.Password,
    });

    private static IOptions<RabbitMqOptions> UnreachableBrokerOptions() => Options.Create(new RabbitMqOptions
    {
        Host = "127.0.0.1",
        Port = 1,
    });

    private static ServiceProvider BuildServices()
    {
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddDataProtection().SetApplicationName("qodrion-outbox-tests");
        return services.BuildServiceProvider();
    }

    private static async Task<T> WithRunningAsync<T>(BackgroundService service, Func<Task<T>> body)
    {
        await service.StartAsync(CancellationToken.None);
        try
        {
            return await body();
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<bool> WaitForDbAsync(ServiceProvider services, Func<QodrionDbContext, Task<bool>> condition) =>
        await RabbitMqTestSupport.WaitUntilAsync(async () =>
        {
            using var scope = services.CreateScope();
            return await condition(scope.ServiceProvider.GetRequiredService<QodrionDbContext>());
        });

    // ---------------- Consumer'lar ----------------

    [RabbitMqFact]
    public async Task ProjectFingerprintResultConsumer_UpdatesTechStack_ForKnownProject_AndIgnoresUnknown()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintCompletedQueue);
        await using var services = BuildServices();
        var logger = new CapturingLogger<ProjectFingerprintResultConsumer>();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var supported = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "A", LocalPathHash = "a" };
        var unsupported = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "B", LocalPathHash = "b" };
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.AddRange(tenant, supported, unsupported);
            await db.SaveChangesAsync();
        }

        var consumer = new ProjectFingerprintResultConsumer(
            BrokerOptions(), services.GetRequiredService<IServiceScopeFactory>(), logger);

        await WithRunningAsync(consumer, async () =>
        {
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ProjectFingerprintCompletedQueue, "bozuk {{");
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintCompletedQueue,
                new ProjectFingerprintCompleted(Guid.NewGuid(), true, null, "{}"));
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintCompletedQueue,
                new ProjectFingerprintCompleted(supported.Id, true, null, "{\"frameworks\":[\"net10.0\"]}"));
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintCompletedQueue,
                new ProjectFingerprintCompleted(unsupported.Id, false, "csproj yok", null));

            Assert.True(await WaitForDbAsync(services, async db =>
                (await db.Projects.FindAsync(supported.Id))!.TechStackJson == "{\"frameworks\":[\"net10.0\"]}"));
            Assert.True(await WaitForDbAsync(services, async db =>
                ((await db.Projects.FindAsync(unsupported.Id))!.TechStackJson ?? "").Contains("csproj yok")));
            return 0;
        });

        Assert.True(logger.Contains(LogLevel.Warning, "proje bulunamadı"));
        Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
    }

    [RabbitMqFact]
    public async Task WindowsAgentHeartbeatConsumer_UpsertsAgentStatus_AndRejectsMalformed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.WindowsAgentHeartbeatQueue);
        await using var services = BuildServices();
        var logger = new CapturingLogger<WindowsAgentHeartbeatConsumer>();
        var sentAt = DateTime.UtcNow.AddSeconds(-3);
        var consumer = new WindowsAgentHeartbeatConsumer(
            BrokerOptions(), services.GetRequiredService<IServiceScopeFactory>(), logger);

        await WithRunningAsync(consumer, async () =>
        {
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentHeartbeatQueue, "bozuk {{");
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentHeartbeatQueue, "null");
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.WindowsAgentHeartbeatQueue, new WindowsAgentHeartbeat(sentAt));

            Assert.True(await WaitForDbAsync(services, async db =>
                (await db.WindowsAgentStatuses.SingleOrDefaultAsync())?.LastHeartbeatAtUtc is { } last
                && Math.Abs((last - sentAt).TotalSeconds) < 1));
            return 0;
        });

        Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
    }

    [RabbitMqFact]
    public async Task RemediationResultConsumer_UpdatesPatchRun_WritesDiff_AndRejectsMalformed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.RemediationDryRunCompletedQueue);
        await using var services = BuildServices();
        var storageRoot = Path.Combine(Path.GetTempPath(), "qodrion-it-remediation-" + Guid.NewGuid());
        var logger = new CapturingLogger<RemediationResultConsumer>();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]", Status = RemediationPlanStatus.Approved };
        var patchRun = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.Queued };
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.AddRange(tenant, plan, patchRun);
            await db.SaveChangesAsync();
        }

        var consumer = new RemediationResultConsumer(
            BrokerOptions(),
            Options.Create(new RemediationOptions { StorageRoot = storageRoot }),
            services.GetRequiredService<IServiceScopeFactory>(),
            logger);
        try
        {
            await WithRunningAsync(consumer, async () =>
            {
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.RemediationDryRunCompletedQueue, "bozuk {{");
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.RemediationDryRunCompletedQueue,
                    new RemediationDryRunCompleted(patchRun.Id, "DryRunSucceeded", "--- a\n+++ b\n", null));

                Assert.True(await WaitForDbAsync(services, async db =>
                    (await db.PatchRuns.FindAsync(patchRun.Id))!.Status == PatchRunStatus.DryRunSucceeded));
                return 0;
            });

            Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
            Assert.True(File.Exists(Path.Combine(storageRoot, $"{patchRun.Id}.diff")));
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }
        }
    }

    [RabbitMqFact]
    public async Task ScanResultConsumer_PersistsFindingsAndRiskScore_AndRejectsMalformed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanCompletedQueue);
        await using var services = BuildServices();
        var logger = new CapturingLogger<ScanResultConsumer>();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning };
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.AddRange(tenant, project, scanRun);
            await db.SaveChangesAsync();
        }

        var consumer = new ScanResultConsumer(
            BrokerOptions(), services.GetRequiredService<IServiceScopeFactory>(), logger);

        await WithRunningAsync(consumer, async () =>
        {
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ScanCompletedQueue, "bozuk {{");
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanCompletedQueue,
                new ScanCompleted(scanRun.Id, project.Id, "Completed", null, null,
                [
                    new ScanFindingMessage("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "High",
                        "src/Settings.cs", 5, 5, "redacted", "hash", "GitleaksSecretScanner", "1.0.0", null),
                ]));

            Assert.True(await WaitForDbAsync(services, async db =>
                (await db.ScanRuns.FindAsync(scanRun.Id))!.Status == ScanStatus.Completed
                && await db.Findings.AnyAsync(f => f.ScanRunId == scanRun.Id)
                && await db.RiskScores.AnyAsync(r => r.ScanRunId == scanRun.Id)));
            return 0;
        });

        Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
    }

    // ---------------- Outbox (QODR-0160) ----------------

    private static (OutboxPublisher Publisher, OutboxDispatcher Dispatcher, ServiceProvider Services, IDataProtector Protector)
        BuildOutbox(IOptions<RabbitMqOptions> broker, OutboxOptions? options = null)
    {
        var services = BuildServices();
        var provider = services.GetRequiredService<IDataProtectionProvider>();
        var dispatcher = new OutboxDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), broker, Options.Create(options ?? new OutboxOptions()),
            new OutboxSignal(), new CapturingLogger<OutboxDispatcher>());
        var scope = services.CreateScope();
        var publisher = new OutboxPublisher(scope.ServiceProvider.GetRequiredService<QodrionDbContext>(), provider, new OutboxSignal());
        return (publisher, dispatcher, services, provider.CreateProtector(OutboxPublisher.ProtectorPurpose));
    }

    [Fact]
    public async Task Outbox_Publish_StoresEncryptedPayload_AndNeverPlainTextTokens()
    {
        var (publisher, _, services, protector) = BuildOutbox(UnreachableBrokerOptions());
        await using var _s = services;
        var scanRunId = Guid.NewGuid();

        await publisher.PublishAsync(new ScanRequested(scanRunId, Guid.NewGuid(), "", [], GitUrl: "https://x-access-token:SECRET-TOKEN@github.com/o/r.git"));
        await publisher.PublishAsync(new ProjectFingerprintRequested(Guid.NewGuid(), "/p", []));
        await publisher.PublishAsync(new RemediationDryRunRequested(Guid.NewGuid(), "/p", []));

        using var scope = services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().OutboxMessages.OrderBy(m => m.Queue).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.Equal(
            new[] { RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.RemediationDryRunRequestedQueue },
            rows.Select(r => r.Queue));
        Assert.All(rows, r => Assert.DoesNotContain("SECRET-TOKEN", r.ProtectedPayload));
        var scanRow = rows.Single(r => r.Queue == RabbitMqOptions.ScanRequestedQueue);
        Assert.Contains("SECRET-TOKEN", protector.Unprotect(scanRow.ProtectedPayload!)); // doğru anahtarla geri açılır
    }

    [Fact]
    public async Task Outbox_WhenBrokerUnreachable_KeepsMessage_WithBackoff_ThenAbandonsAndWipesPayload()
    {
        var (publisher, dispatcher, services, protector) = BuildOutbox(UnreachableBrokerOptions(), new OutboxOptions { MaxAttempts = 3 });
        await using var _s = services;
        await publisher.PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));

        async Task<OutboxMessage> RunAsync()
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var row = await db.OutboxMessages.SingleAsync();
            row.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1); // vadesi geldi say
            await db.SaveChangesAsync();
            Assert.Equal(0, await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));
            return await db.OutboxMessages.AsNoTracking().SingleAsync();
        }

        var first = await RunAsync();
        Assert.Equal(1, first.Attempts);
        Assert.NotNull(first.ProtectedPayload);   // mesaj KAYBOLMADI
        Assert.True(first.NextAttemptAtUtc > DateTime.UtcNow);
        Assert.NotNull(first.LastError);

        await RunAsync();
        var last = await RunAsync();
        Assert.Equal(3, last.Attempts);
        Assert.NotNull(last.AbandonedAtUtc);
        Assert.Null(last.ProtectedPayload);        // vazgeçilince token vb. saklanmaz
    }

    [Fact]
    public async Task Outbox_NotDueOrAbandonedRows_AreNotDispatched()
    {
        var (publisher, dispatcher, services, protector) = BuildOutbox(UnreachableBrokerOptions());
        await using var _s = services;
        await publisher.PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var row = await db.OutboxMessages.SingleAsync();
        row.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(5);
        await db.SaveChangesAsync();

        Assert.Equal(0, await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));
        Assert.Equal(0, (await db.OutboxMessages.AsNoTracking().SingleAsync()).Attempts); // hiç denenmedi
    }

    [RabbitMqFact]
    public async Task Outbox_Dispatcher_DeliversToTheRightQueues_AndDeletesRows_AndRecoversAfterOutage()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.RemediationDryRunRequestedQueue);
        var (publisher, _, services, protector) = BuildOutbox(BrokerOptions());
        await using var _s = services;
        var scanRunId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var patchRunId = Guid.NewGuid();

        // 1) Kesinti: broker erişilemezken yazılan mesaj outbox'ta bekler.
        var outageDispatcher = new OutboxDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), UnreachableBrokerOptions(), Options.Create(new OutboxOptions()),
            new OutboxSignal(), new CapturingLogger<OutboxDispatcher>());
        await publisher.PublishAsync(new ScanRequested(scanRunId, projectId, "/p", []));
        await publisher.PublishAsync(new ProjectFingerprintRequested(projectId, "/p", []));
        await publisher.PublishAsync(new RemediationDryRunRequested(patchRunId, "/p", []));
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            Assert.Equal(0, await outageDispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));
            Assert.Equal(3, await db.OutboxMessages.CountAsync());
            foreach (var row in db.OutboxMessages)
            {
                row.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            }

            await db.SaveChangesAsync();
        }

        // 2) Broker geri geldi: aynı satırlar teslim edilir ve silinir.
        var dispatcher = new OutboxDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), BrokerOptions(), Options.Create(new OutboxOptions()),
            new OutboxSignal(), new CapturingLogger<OutboxDispatcher>());
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            Assert.Equal(3, await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));
            Assert.Equal(0, await db.OutboxMessages.CountAsync());
        }

        Assert.NotNull(await RabbitMqTestSupport.WaitForMessageAsync<ScanRequested>(
            RabbitMqOptions.ScanRequestedQueue, m => m.ScanRunId == scanRunId));
        Assert.NotNull(await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintRequested>(
            RabbitMqOptions.ProjectFingerprintQueue, m => m.ProjectId == projectId));
        Assert.NotNull(await RabbitMqTestSupport.WaitForMessageAsync<RemediationDryRunRequested>(
            RabbitMqOptions.RemediationDryRunRequestedQueue, m => m.PatchRunId == patchRunId));
    }

    [RabbitMqFact]
    public async Task Outbox_BackgroundService_DeliversPublishedMessagesOnItsOwn()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue);
        var (publisher, dispatcher, services, _) = BuildOutbox(BrokerOptions(), new OutboxOptions { PollSeconds = 1 });
        await using var _s = services;
        var scanRunId = Guid.NewGuid();
        await publisher.PublishAsync(new ScanRequested(scanRunId, Guid.NewGuid(), "/p", []));

        await WithRunningAsync(dispatcher, async () =>
        {
            Assert.NotNull(await RabbitMqTestSupport.WaitForMessageAsync<ScanRequested>(
                RabbitMqOptions.ScanRequestedQueue, m => m.ScanRunId == scanRunId));
            Assert.True(await WaitForDbAsync(services, async db => !await db.OutboxMessages.AnyAsync()));
            return 0;
        });
    }

    [Fact]
    public async Task Outbox_DisabledDispatcher_DoesNothing_AndSignalAccumulates()
    {
        var services = BuildServices();
        await using var _s = services;
        var signal = new OutboxSignal();
        var dispatcher = new OutboxDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), UnreachableBrokerOptions(), Options.Create(new OutboxOptions { Enabled = false }),
            signal, new CapturingLogger<OutboxDispatcher>());
        await dispatcher.StartAsync(CancellationToken.None);
        await dispatcher.StopAsync(CancellationToken.None);

        signal.Notify();
        signal.Notify();
        await signal.WaitAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None); // anında döner, birikenleri tüketir
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await signal.WaitAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None); // sinyal kalmadı → zaman aşımı
        Assert.True(sw.ElapsedMilliseconds >= 80);
    }

    [Fact]
    public async Task Consumers_WhenBrokerUnreachable_LogWarningAndStopCleanly()
    {
        await using var services = BuildServices();
        var scopeFactory = services.GetRequiredService<IServiceScopeFactory>();
        var fingerprintLogger = new CapturingLogger<ProjectFingerprintResultConsumer>();
        var scanLogger = new CapturingLogger<ScanResultConsumer>();
        var remediationLogger = new CapturingLogger<RemediationResultConsumer>();
        var heartbeatLogger = new CapturingLogger<WindowsAgentHeartbeatConsumer>();

        var consumers = new BackgroundService[]
        {
            new ProjectFingerprintResultConsumer(UnreachableBrokerOptions(), scopeFactory, fingerprintLogger),
            new ScanResultConsumer(UnreachableBrokerOptions(), scopeFactory, scanLogger),
            new RemediationResultConsumer(UnreachableBrokerOptions(), Options.Create(new RemediationOptions()), scopeFactory, remediationLogger),
            new WindowsAgentHeartbeatConsumer(UnreachableBrokerOptions(), scopeFactory, heartbeatLogger),
        };

        foreach (var consumer in consumers)
        {
            await consumer.StartAsync(CancellationToken.None);
        }

        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(
            fingerprintLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            scanLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            remediationLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            heartbeatLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı")), TimeSpan.FromSeconds(20)));

        foreach (var consumer in consumers)
        {
            await consumer.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
