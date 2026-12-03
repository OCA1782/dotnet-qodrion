using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Messaging;
using Qodrion.Tests.Shared;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0161 (Faz 1) — veri kaybı ve güvenlik önlemleri.</summary>
public class Phase1ReliabilityTests
{
    private static QodrionDbContext CreateContext(ICurrentTenant? tenant = null, string? name = null) =>
        new(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(name ?? Guid.NewGuid().ToString()).Options, tenant);

    private sealed class FakeTenant(Guid? id) : ICurrentTenant
    {
        public Guid? TenantId { get; } = id;
    }

    // ---------------- Takılı iş bekçisi ----------------

    [Fact]
    public async Task Reconciler_FailsStuckScansAndPatchRuns_AndLeavesFreshAndFinishedOnes()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
        var now = DateTime.UtcNow;
        var old = now.AddHours(-3);
        var stuckScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = old };
        var stuckQueued = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = old };
        var freshScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = now.AddMinutes(-5) };
        var doneScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed, CreatedAtUtc = old };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]", Status = RemediationPlanStatus.Approved };
        var stuckPatch = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.DryRunning, CreatedAtUtc = old };
        var donePatch = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.DryRunSucceeded, CreatedAtUtc = old };
        db.AddRange(tenant, project, stuckScan, stuckQueued, freshScan, doneScan, plan, stuckPatch, donePatch);
        await db.SaveChangesAsync();

        var count = await StuckJobReconciler.RunOnceAsync(db, new AuditLogger(db), TimeSpan.FromMinutes(60), now);

        Assert.Equal(3, count);
        Assert.Equal(ScanStatus.Failed, (await db.ScanRuns.FindAsync(stuckScan.Id))!.Status);
        Assert.Equal(ScanStatus.Failed, (await db.ScanRuns.FindAsync(stuckQueued.Id))!.Status);
        Assert.NotNull((await db.ScanRuns.FindAsync(stuckScan.Id))!.FinishedAtUtc);
        Assert.Equal(ScanStatus.Queued, (await db.ScanRuns.FindAsync(freshScan.Id))!.Status);
        Assert.Equal(ScanStatus.Completed, (await db.ScanRuns.FindAsync(doneScan.Id))!.Status);
        var patch = (await db.PatchRuns.FindAsync(stuckPatch.Id))!;
        Assert.Equal(PatchRunStatus.Failed, patch.Status);
        Assert.Contains("Zaman aşımı", patch.ValidationDiagnostics);
        Assert.Equal(PatchRunStatus.DryRunSucceeded, (await db.PatchRuns.FindAsync(donePatch.Id))!.Status);
        var actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
        Assert.Equal(2, actions.Count(a => a == "ScanRunTimedOut"));
        Assert.Single(actions, a => a == "PatchRunTimedOut");

        // İkinci tur: artık takılı iş yok (idempotent).
        Assert.Equal(0, await StuckJobReconciler.RunOnceAsync(db, new AuditLogger(db), TimeSpan.FromMinutes(60), now));
    }

    [Fact]
    public async Task Reconciler_BackgroundService_RunsAndStopsCleanly_AndHonoursDisabledFlag()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IAuditLogger, AuditLogger>();
        await using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
            var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
            db.AddRange(tenant, project, new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = DateTime.UtcNow.AddHours(-5) });
            await db.SaveChangesAsync();
        }

        var disabled = new StuckJobReconciler(provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new ReconcilerOptions { Enabled = false }), NullLogger<StuckJobReconciler>.Instance);
        await disabled.StartAsync(CancellationToken.None);
        await disabled.StopAsync(CancellationToken.None);
        using (var scope = provider.CreateScope())
        {
            Assert.Equal(ScanStatus.Queued, (await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().ScanRuns.SingleAsync()).Status);
        }

        var enabled = new StuckJobReconciler(provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new ReconcilerOptions { StuckAfterMinutes = 60, CheckEveryMinutes = 60 }), NullLogger<StuckJobReconciler>.Instance);
        await enabled.StartAsync(CancellationToken.None);
        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(async () =>
        {
            using var scope = provider.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().ScanRuns.SingleAsync()).Status == ScanStatus.Failed;
        }, TimeSpan.FromSeconds(10)));
        await enabled.StopAsync(CancellationToken.None);
    }

    // ---------------- Tenant global filtresi ----------------

    [Fact]
    public async Task TenantFilter_HidesOtherTenantsRows_WithoutAnyWhereClause()
    {
        var name = Guid.NewGuid().ToString();
        var a = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var b = new Tenant { Id = Guid.NewGuid(), Name = "B" };
        await using (var seed = CreateContext(null, name))
        {
            seed.AddRange(a, b,
                new Project { Id = Guid.NewGuid(), TenantId = a.Id, Name = "A-proj", LocalPathHash = "1" },
                new Project { Id = Guid.NewGuid(), TenantId = b.Id, Name = "B-proj", LocalPathHash = "2" },
                new User { Id = Guid.NewGuid(), TenantId = a.Id, Username = "ua", DisplayName = "A", PasswordHash = "x" },
                new User { Id = Guid.NewGuid(), TenantId = b.Id, Username = "ub", DisplayName = "B", PasswordHash = "x" },
                new AuditLog { Id = Guid.NewGuid(), TenantId = b.Id, Action = "X", EntityType = "T", EntityId = "1" });
            await seed.SaveChangesAsync();
        }

        await using var asA = CreateContext(new FakeTenant(a.Id), name);
        Assert.Equal(["A-proj"], await asA.Projects.Select(p => p.Name).ToListAsync());
        Assert.Equal(["ua"], await asA.Users.Select(u => u.Username).ToListAsync());
        Assert.Empty(await asA.AuditLogs.ToListAsync());
        Assert.Equal(2, await asA.Projects.IgnoreQueryFilters().CountAsync());

        await using var anonymous = CreateContext(new FakeTenant(null), name); // arka plan / kimliksiz uç
        Assert.Equal(2, await anonymous.Projects.CountAsync());
        await using var noProvider = CreateContext(null, name);
        Assert.Equal(2, await noProvider.Users.CountAsync());
    }

    // ---------------- Endpoint sözleşmesi ----------------

    private static readonly HashSet<string> AnonymousAllowlist =
    [
        "/api/auth/status", "/api/auth/login", "/api/setup/first-admin", "/api/tenants",
    ];

    [Fact]
    public async Task EveryApiEndpoint_RequiresAuthorization_UnlessExplicitlyAllowlisted()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/")).ToList();
        Assert.True(endpoints.Count > 50, "Endpoint keşfi çalışmıyor.");

        var violations = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!;
            if (AnonymousAllowlist.Contains(route))
            {
                continue;
            }

            if (endpoint.Metadata.GetMetadata<IAuthorizeData>() is null)
            {
                violations.Add($"{route}: RequireAuthorization yok");
                continue;
            }

            var path = System.Text.RegularExpressions.Regex.Replace(route, @"\{[^}]+\}", Guid.NewGuid().ToString());
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods)
            {
                var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
                if (response.StatusCode != HttpStatusCode.Unauthorized)
                {
                    violations.Add($"{method} {route}: anonim istek {(int)response.StatusCode} döndü (401 beklenirdi)");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public async Task MessagingOps_IsAdminOnly_AndReportsOutboxAndBrokerState()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("Qodrion Local", "Admin", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.OutboxMessages.AddRange(
                new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x", CreatedAtUtc = DateTime.UtcNow.AddSeconds(-30), NextAttemptAtUtc = DateTime.UtcNow },
                new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", CreatedAtUtc = DateTime.UtcNow, NextAttemptAtUtc = DateTime.UtcNow, AbandonedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/ops/messaging");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<MessagingStatusResponse>();
        Assert.Equal(1, body!.Outbox.Pending);
        Assert.Equal(1, body.Outbox.Abandoned);
        Assert.True(body.Outbox.OldestPendingAgeSeconds >= 29);
        if (!RabbitMqTestSupport.IsConfigured) // yerelde broker yok → erişilemez; CI'da config'li ama API localhost'a bakar
        {
            Assert.False(body.BrokerReachable);
        }
    }

    // ---------------- Dead-letter ----------------

    [RabbitMqFact]
    public async Task DeadLetter_RetriesTransientFailures_ThenMovesToDeadQueue_AndSendsMalformedDirectly()
    {
        const string queue = "qodrion.test.deadletter";
        await RabbitMqTestSupport.PurgeAsync(queue, DeadLetter.QueueFor(queue));
        var factory = new ConnectionFactory
        {
            HostName = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port,
            UserName = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        async Task<BasicDeliverEventArgs> TakeAsync(string q)
        {
            for (var i = 0; i < 100; i++)
            {
                var got = await channel.BasicGetAsync(q, autoAck: false);
                if (got is not null)
                {
                    return new BasicDeliverEventArgs("t", got.DeliveryTag, got.Redelivered, got.Exchange, got.RoutingKey, got.BasicProperties!, got.Body);
                }

                await Task.Delay(50);
            }

            throw new TimeoutException(q);
        }

        // Geçici hata: attempt 0 → 1 → 2 yeniden kuyruğa; 3. hatada dead-letter.
        await RabbitMqTestSupport.PublishRawAsync(queue, "{\"x\":1}");
        for (var expectedAttempt = 1; expectedAttempt < DeadLetter.MaxAttempts; expectedAttempt++)
        {
            var delivery = await TakeAsync(queue);
            await DeadLetter.HandleFailureAsync(channel, queue, delivery, new InvalidOperationException("db yok"), NullLogger.Instance, CancellationToken.None);
            var again = await TakeAsync(queue);
            Assert.Equal(expectedAttempt, DeadLetter.ReadAttempt(again.BasicProperties.Headers));
            await channel.BasicNackAsync(again.DeliveryTag, false, requeue: true); // sonraki tur için geri koy
            await Task.Delay(50);
        }

        var last = await TakeAsync(queue);
        await DeadLetter.HandleFailureAsync(channel, queue, last, new InvalidOperationException("db yok"), NullLogger.Instance, CancellationToken.None);
        var dead = await TakeAsync(DeadLetter.QueueFor(queue));
        Assert.Equal("{\"x\":1}", System.Text.Encoding.UTF8.GetString(dead.Body.ToArray()));
        Assert.Equal(queue, System.Text.Encoding.UTF8.GetString((byte[])dead.BasicProperties.Headers!["x-source-queue"]!));
        Assert.Contains("InvalidOperationException", System.Text.Encoding.UTF8.GetString((byte[])dead.BasicProperties.Headers!["x-error"]!));
        await channel.BasicAckAsync(dead.DeliveryTag, false);
        Assert.Equal(0u, await RabbitMqTestSupport.MessageCountAsync(queue));

        // Kalıcı hata (bozuk JSON): yeniden denenmeden doğrudan dead-letter.
        await RabbitMqTestSupport.PublishRawAsync(queue, "bozuk {{");
        var poison = await TakeAsync(queue);
        await DeadLetter.HandleFailureAsync(channel, queue, poison, new System.Text.Json.JsonException("bozuk"), NullLogger.Instance, CancellationToken.None);
        var poisonDead = await TakeAsync(DeadLetter.QueueFor(queue));
        Assert.Equal("bozuk {{", System.Text.Encoding.UTF8.GetString(poisonDead.Body.ToArray()));
        Assert.Equal(0u, await RabbitMqTestSupport.MessageCountAsync(queue));
        await channel.BasicAckAsync(poisonDead.DeliveryTag, false);
    }

    [Fact]
    public void DeadLetter_ReadAttempt_HandlesAllHeaderShapes()
    {
        Assert.Equal(0, DeadLetter.ReadAttempt(null));
        Assert.Equal(0, DeadLetter.ReadAttempt(new Dictionary<string, object?>()));
        Assert.Equal(2, DeadLetter.ReadAttempt(new Dictionary<string, object?> { ["x-attempt"] = 2 }));
        Assert.Equal(3, DeadLetter.ReadAttempt(new Dictionary<string, object?> { ["x-attempt"] = 3L }));
        Assert.Equal(4, DeadLetter.ReadAttempt(new Dictionary<string, object?> { ["x-attempt"] = "4"u8.ToArray() }));
        Assert.Equal(0, DeadLetter.ReadAttempt(new Dictionary<string, object?> { ["x-attempt"] = "abc" }));
        Assert.Equal("q.dead", DeadLetter.QueueFor("q"));
    }

    // ---------------- Outbox kira talebi (PostgreSQL) ----------------

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")))
            {
                Skip = "PostgreSQL yok: QODRION_TEST_POSTGRES ayarlayın.";
            }
        }
    }

    [PostgresFact]
    public async Task Outbox_ClaimDue_WithSkipLocked_NeverHandsTheSameRowToTwoDispatchers()
    {
        var admin = Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")!;
        var databaseName = "qodrion_outbox_" + Guid.NewGuid().ToString("N");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = databaseName }.ConnectionString;
        await using (var conn = new NpgsqlConnection(admin))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", conn).ExecuteNonQueryAsync();
        }

        try
        {
            QodrionDbContext Context() => new(new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql(connectionString).Options);
            await using (var setup = Context())
            {
                await setup.Database.MigrateAsync();
                for (var i = 0; i < 40; i++)
                {
                    setup.OutboxMessages.Add(new OutboxMessage
                    {
                        Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x",
                        CreatedAtUtc = DateTime.UtcNow.AddSeconds(i - 100), NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1),
                    });
                }

                await setup.SaveChangesAsync();
            }

            OutboxDispatcher NewDispatcher() => new(
                null!, Options.Create(new RabbitMqOptions()), Options.Create(new OutboxOptions { BatchSize = 10, LeaseSeconds = 300 }),
                new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance);

            // 4 dispatcher AYNI ANDA talep eder: sonuç kümeleri ayrık ve toplam 40 olmalı.
            var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                await using var db = Context();
                return (await NewDispatcher().ClaimDueAsync(db, CancellationToken.None)).Select(m => m.Id).ToList();
            }));
            var all = claims.SelectMany(c => c).ToList();
            Assert.Equal(40, all.Count);
            Assert.Equal(40, all.Distinct().Count());

            // Kiradaki satırlar tekrar talep edilemez.
            await using var again = Context();
            Assert.Empty(await NewDispatcher().ClaimDueAsync(again, CancellationToken.None));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(admin);
            await conn.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", conn).ExecuteNonQueryAsync();
        }
    }
}
