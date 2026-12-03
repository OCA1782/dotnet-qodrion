using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Findings;
using Qodrion.Api.Remediation;
using Qodrion.Api.Reports;
using Qodrion.Tests.Shared;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0159 — periyodik arka plan job'larının (retention/suppression expiry)
/// `ExecuteAsync` döngüsünün testi. İş mantığı (`RunOnceAsync`) başka testlerde
/// kapsanıyor; burada döngünün kendisi doğrulanır: DB varken hata vermeden
/// çalışır ve temiz kapanır, DB/DI hatasında loglayıp ÇÖKMEZ ve temiz kapanır.
/// </summary>
public class BackgroundJobLoopTests
{
    private sealed record Job(string Name, Func<IServiceScopeFactory, (BackgroundService Service, Func<string?> Error)> Create);

    private static (BackgroundService, Func<string?>) Wrap<T>(Func<CapturingLogger<T>, BackgroundService> create)
    {
        var logger = new CapturingLogger<T>();
        return (create(logger), () => logger.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message + " :: " + e.Exception).FirstOrDefault());
    }

    private static readonly Job[] Jobs =
    [
        new("ReportRetentionJob", f => Wrap<ReportRetentionJob>(l => new ReportRetentionJob(f, l))),
        new("PatchRunRetentionJob", f => Wrap<PatchRunRetentionJob>(l => new PatchRunRetentionJob(f, l))),
        new("PromptRunRetentionJob", f => Wrap<PromptRunRetentionJob>(l => new PromptRunRetentionJob(f, l))),
        new("ArtifactRetentionJob", f => Wrap<ArtifactRetentionJob>(l => new ArtifactRetentionJob(f, l))),
        new("SuppressionExpiryJob", f => Wrap<SuppressionExpiryJob>(l => new SuppressionExpiryJob(f, l))),
    ];

    public static IEnumerable<object[]> JobNames() => Jobs.Select(j => new object[] { j.Name });

    private static ServiceProvider BuildServices(bool withDatabase)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (withDatabase)
        {
            var dbName = Guid.NewGuid().ToString();
            services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(dbName));
            services.AddScoped<Qodrion.Api.Audit.IAuditLogger, Qodrion.Api.Audit.AuditLogger>();
        }

        return services.BuildServiceProvider();
    }

    [Theory]
    [MemberData(nameof(JobNames))]
    public async Task Job_WithDatabase_RunsFirstIterationWithoutErrorAndStopsCleanly(string name)
    {
        await using var services = BuildServices(withDatabase: true);
        var (service, error) = Jobs.Single(j => j.Name == name).Create(services.GetRequiredService<IServiceScopeFactory>());

        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var logged = error();
        Assert.True(logged is null, logged);
    }

    [Theory]
    [MemberData(nameof(JobNames))]
    public async Task Job_WhenDependenciesMissing_LogsErrorAndKeepsRunningUntilStopped(string name)
    {
        await using var services = BuildServices(withDatabase: false);
        var (service, error) = Jobs.Single(j => j.Name == name).Create(services.GetRequiredService<IServiceScopeFactory>());

        await service.StartAsync(CancellationToken.None);
        var errorLogged = await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(error() is not null), TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(errorLogged, "Bağımlılık eksikken hata loglanmalıydı.");
    }
}
