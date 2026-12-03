using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Health;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0164 — ZAMAN bağımlılığı enjekte edilebilir (TimeProvider). Gerçek saate/uykuya bağlı testler CPU çekişmesinde
/// flake üretir; bunlar saati elle ilerleterek deterministik çalışır.
/// </summary>
public class Phase4TimeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static (QodrionDbContext Db, ServiceProvider Services) NewDb()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<Qodrion.Api.Audit.IAuditLogger, Qodrion.Api.Audit.AuditLogger>();
        services.AddDataProtection().SetApplicationName("qodrion-time-tests");
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(dbName));
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<QodrionDbContext>(), provider);
    }

    private static OutboxDispatcher Dispatcher(TimeProvider time, int maxAttempts = 20) => new(
        null!, Options.Create(new RabbitMqOptions { Host = "127.0.0.1", Port = 1 }),
        Options.Create(new OutboxOptions { MaxAttempts = maxAttempts }), new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance, time);

    [Fact]
    public async Task Outbox_StampsTimesFromTheProvider_AndBacksOffExponentiallyWithoutSleeping()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(T0);
        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(OutboxPublisher.ProtectorPurpose);
        var publisher = new OutboxPublisher(db, services.GetRequiredService<IDataProtectionProvider>(), new OutboxSignal(), time);
        await publisher.PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));

        var row = await db.OutboxMessages.SingleAsync();
        Assert.Equal(T0.UtcDateTime, row.CreatedAtUtc);
        Assert.Equal(T0.UtcDateTime, row.NextAttemptAtUtc);

        var dispatcher = Dispatcher(time);
        await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None); // 1. başarısızlık → +2 sn
        Assert.Equal(T0.UtcDateTime.AddSeconds(2), (await db.OutboxMessages.SingleAsync()).NextAttemptAtUtc);

        // Vadesi gelmeden bir şey yapılmaz.
        time.Advance(TimeSpan.FromSeconds(1));
        await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None);
        Assert.Equal(1, (await db.OutboxMessages.SingleAsync()).Attempts);

        time.Advance(TimeSpan.FromSeconds(1)); // artık vade geldi
        await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None); // 2. başarısızlık → +4 sn
        var second = await db.OutboxMessages.SingleAsync();
        Assert.Equal(2, second.Attempts);
        Assert.Equal(T0.UtcDateTime.AddSeconds(2).AddSeconds(4), second.NextAttemptAtUtc);
    }

    [Fact]
    public async Task Outbox_AbandonmentTimestamp_ComesFromTheProvider()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(T0);
        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(OutboxPublisher.ProtectorPurpose);
        await new OutboxPublisher(db, services.GetRequiredService<IDataProtectionProvider>(), new OutboxSignal(), time)
            .PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));

        await Dispatcher(time, maxAttempts: 1).DispatchPendingAsync(db, protector, CancellationToken.None);

        var row = await db.OutboxMessages.SingleAsync();
        Assert.Equal(T0.UtcDateTime, row.AbandonedAtUtc);
        Assert.Null(row.ProtectedPayload);
    }

    [Fact]
    public async Task OutboxHealth_TurnsDegradedWhenTimeAdvancesPastTheStaleLimit()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(T0);
        db.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x", CreatedAtUtc = T0.UtcDateTime, NextAttemptAtUtc = T0.UtcDateTime });
        await db.SaveChangesAsync();
        var check = new OutboxHealthCheck(db, time);

        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
        time.Advance(OutboxHealthCheck.MaxPendingAge - TimeSpan.FromSeconds(1));
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
    }

    [Fact]
    public async Task Reconciler_UsesTheProviderClock_ForItsBackgroundSweep()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
        // Gerçek saate göre TAZE ama sahte saate göre 3 saat ESKİ: bekçi sahte saati kullanıyorsa takılı sayar.
        db.AddRange(tenant, project, new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = T0.UtcDateTime });
        await db.SaveChangesAsync();
        var time = new FakeTimeProvider(T0.AddHours(3));

        var reconciler = new StuckJobReconciler(services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new ReconcilerOptions { StuckAfterMinutes = 60, CheckEveryMinutes = 60 }),
            NullLogger<StuckJobReconciler>.Instance, time);
        await reconciler.StartAsync(CancellationToken.None);
        var failed = false;
        for (var i = 0; i < 200 && !failed; i++)
        {
            using var scope = services.CreateScope();
            var check = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            failed = (await check.ScanRuns.SingleAsync()).Status == ScanStatus.Failed;
            if (!failed)
            {
                await Task.Delay(50);
            }
        }

        await reconciler.StopAsync(CancellationToken.None);
        Assert.True(failed);
    }
}
