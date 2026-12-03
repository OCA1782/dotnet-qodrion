using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Risk;
using Qodrion.Tests.Shared;
using RabbitMQ.Client;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0164 — mutasyon testinin (Stryker) HAYATTA KALAN mutantlarını öldüren, kesin değer/sınır doğrulayan testler.
/// Satır kapsamı bu kodun çalıştığını gösteriyordu; ama sonuçlar (kesin skorlar, sıralama, sınır koşulları) doğrulanmıyordu.
/// </summary>
public class Phase4MutationKillerTests
{
    private static Finding F(string rule, FindingCategory cat, FindingSeverity sev, FindingConfidence conf, string file = "a.cs") => new()
    {
        Id = Guid.NewGuid(), ScanRunId = Guid.NewGuid(), RuleId = rule, Title = "t", Category = cat, Severity = sev,
        Confidence = conf, FilePath = file, EvidenceType = "test", AnalyzerName = "T", AnalyzerVersion = "1",
    };

    // ---------------- RiskScoreCalculator: kesin değerler ----------------

    [Fact]
    public void RiskScore_ExactBreakdownAndWeightedTotal_ForAMixedFindingSet()
    {
        var findings = new List<Finding>
        {
            F("QD-DOTNET-SEC-001", FindingCategory.Security, FindingSeverity.Critical, FindingConfidence.High, "a.cs"),
            F("QD-DOTNET-ARCH-001", FindingCategory.Architecture, FindingSeverity.Low, FindingConfidence.Low, "a.cs"),
            F("QD-DOTNET-ARCH-002", FindingCategory.Architecture, FindingSeverity.Low, FindingConfidence.Low, "a.cs"),
            F("QD-DOTNET-TEST-001", FindingCategory.Test, FindingSeverity.Low, FindingConfidence.Low, "b.cs"),
        };

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Normal);

        Assert.Equal(100, result.Factors.SeverityFactor);          // en yüksek (Max)
        Assert.Equal(50, result.Factors.BusinessCriticalityFactor);
        Assert.Equal(60, result.Factors.BlastRadiusFactor);        // a.cs'te 3 bulgu × 20
        Assert.Equal(100, result.Factors.TestCoverageRiskFactor);  // karışık sette TEST kuralı VAR (Any)
        Assert.Equal(40, result.Factors.ConfidenceFactor);         // (100+20+20+20)/4 = 40 (ortalama)
        // 0.40*100 + 0.20*50 + 0.20*60 + 0.10*100 + 0.10*40 = 40+10+12+10+4 = 76
        Assert.Equal(76, result.OverallScore);
    }

    [Fact]
    public void RiskScore_BlastRadiusIsCappedAt100_AndNoTestRuleMeansZeroTestFactor()
    {
        var findings = Enumerable.Range(0, 6)
            .Select(i => F($"QD-DOTNET-ARCH-{i:000}", FindingCategory.Architecture, FindingSeverity.Medium, FindingConfidence.Medium, "same.cs"))
            .ToList();

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Low);

        Assert.Equal(100, result.Factors.BlastRadiusFactor); // 6×20=120 → 100'e sınırlı
        Assert.Equal(0, result.Factors.TestCoverageRiskFactor);
        Assert.Equal(40, result.Factors.SeverityFactor);
        Assert.Equal(60, result.Factors.ConfidenceFactor);
        // 0.40*40 + 0.20*25 + 0.20*100 + 0 + 0.10*60 = 16+5+20+0+6 = 47
        Assert.Equal(47, result.OverallScore);
    }

    // ---------------- GateEvaluator ----------------

    [Fact]
    public void Gate_CriticalNonSecurityFinding_DoesNotForceABlock()
    {
        var findings = new List<Finding> { F("QD-DOTNET-ARCH-001", FindingCategory.Architecture, FindingSeverity.Critical, FindingConfidence.High) };
        Assert.Equal(GateResult.Pass, GateEvaluator.Evaluate(10, findings));
        var security = new List<Finding> { F("QD-DOTNET-SEC-001", FindingCategory.Security, FindingSeverity.High, FindingConfidence.High) };
        Assert.Equal(GateResult.Pass, GateEvaluator.Evaluate(10, security)); // Security ama Critical değil
    }

    // ---------------- LegacyObsolescenceIndexCalculator: kesin değerler ----------------

    private static Finding L(string rule) => F(rule, FindingCategory.Legacy, FindingSeverity.Medium, FindingConfidence.High);

    [Fact]
    public void LegacyIndex_AllFactorsCombine_ToTheDocumentedWeights()
    {
        // EOL-001 (100×0.30) + DEP-001 (100×0.20) + 2 pattern (50×0.20) + build 50×0.15 + 1 blocker (50×0.15) = 75
        var findings = new[] { L("QD-LEGACY-EOL-001"), L("QD-LEGACY-DEP-001"), L("QD-LEGACY-PATTERN-001"), L("QD-LEGACY-PATTERN-002") };
        Assert.Equal(75, LegacyObsolescenceIndexCalculator.Calculate(findings));
    }

    [Theory]
    [InlineData("QD-LEGACY-EOL-002", 22)]    // 0.30*50 + 7.5 = 22.5 → 22
    [InlineData("QD-LEGACY-DEP-001", 28)]    // 0.20*100 + 7.5 = 27.5 → 28
    [InlineData("QD-LEGACY-PATTERN-001", 12)] // 0.20*25 + 7.5 = 12.5 → 12
    [InlineData("QD-LEGACY-PATTERN-002", 20)] // 0.20*25 + 0.15*50 + 7.5 = 20
    [InlineData("QD-DOTNET-ARCH-001", 8)]    // yalnızca sabit build faktörü: 7.5 → 8
    public void LegacyIndex_SingleRule_ProducesItsExactContribution(string rule, int expected)
    {
        Assert.Equal(expected, LegacyObsolescenceIndexCalculator.Calculate([L(rule)]));
    }

    [Fact]
    public void LegacyIndex_Eol001WinsOverEol002_AndFactorsAreClampedAt100()
    {
        Assert.Equal(38, LegacyObsolescenceIndexCalculator.Calculate([L("QD-LEGACY-EOL-001"), L("QD-LEGACY-EOL-002")])); // 30+7.5 = 37.5 → 38 (çifte yuvarlama)
    }

    [Fact]
    public void LegacyIndex_ManyBlockers_ClampEachFactorAt100()
    {
        var many = Enumerable.Range(0, 5).Select(_ => L("QD-LEGACY-PATTERN-002")).ToList();
        // wcf: min(100,125)=100 → 20 ; migration: min(100,250)=100 → 15 ; build 7.5 → 42.5 → 42
        Assert.Equal(42, LegacyObsolescenceIndexCalculator.Calculate(many));
    }

    // ---------------- ClaimsPrincipalExtensions ----------------

    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));

    [Fact]
    public void GetUserId_PrefersNameIdentifier_FallsBackToSub_AndRejectsGarbage()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Equal(a, Principal(new Claim(ClaimTypes.NameIdentifier, a.ToString())).GetUserId());
        Assert.Equal(b, Principal(new Claim("sub", b.ToString())).GetUserId());
        Assert.Equal(a, Principal(new Claim(ClaimTypes.NameIdentifier, a.ToString()), new Claim("sub", b.ToString())).GetUserId());
        Assert.Null(Principal(new Claim(ClaimTypes.NameIdentifier, "değil-guid")).GetUserId());
        Assert.Null(Principal().GetUserId());
    }

    [Fact]
    public void GetTenantId_ReadsOnlyTheTenantClaim()
    {
        var t = Guid.NewGuid();
        Assert.Equal(t, Principal(new Claim("tenant_id", t.ToString())).GetTenantId());
        Assert.Null(Principal(new Claim("sub", t.ToString())).GetTenantId());
        Assert.Null(Principal(new Claim("tenant_id", "x")).GetTenantId());
    }

    // ---------------- Reconciler sınır koşulları ----------------

    [Fact]
    public async Task Reconciler_BoundaryIsStrict_ExactlyAtTheCutoffIsNotStuck()
    {
        var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]", Status = RemediationPlanStatus.Approved };
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        var cutoff = now - TimeSpan.FromMinutes(60);
        var atCutoffScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = cutoff };
        var pastCutoffScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = cutoff.AddTicks(-1) };
        var atCutoffPatch = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.Queued, CreatedAtUtc = cutoff };
        var pastCutoffPatch = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.Queued, CreatedAtUtc = cutoff.AddTicks(-1) };
        db.AddRange(tenant, project, plan, atCutoffScan, pastCutoffScan, atCutoffPatch, pastCutoffPatch);
        await db.SaveChangesAsync();

        var count = await StuckJobReconciler.RunOnceAsync(db, new AuditLogger(db), TimeSpan.FromMinutes(60), now);

        Assert.Equal(2, count);
        Assert.Equal(ScanStatus.Queued, (await db.ScanRuns.FindAsync(atCutoffScan.Id))!.Status);
        Assert.Equal(ScanStatus.Failed, (await db.ScanRuns.FindAsync(pastCutoffScan.Id))!.Status);
        Assert.Equal(PatchRunStatus.Queued, (await db.PatchRuns.FindAsync(atCutoffPatch.Id))!.Status);
        Assert.Equal(PatchRunStatus.Failed, (await db.PatchRuns.FindAsync(pastCutoffPatch.Id))!.Status);
        Assert.Equal(now, (await db.ScanRuns.FindAsync(pastCutoffScan.Id))!.FinishedAtUtc);
    }

    // ---------------- Outbox: sıralama, vade sınırı, geri çekilme sınırı ----------------

    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static (QodrionDbContext Db, ServiceProvider Services) NewDb()
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("qodrion-mut-tests");
        var name = Guid.NewGuid().ToString();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(name));
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<QodrionDbContext>(), provider);
    }

    private static OutboxDispatcher Dispatcher(TimeProvider time, int batch = 50, int backoffCap = 60) => new(
        null!, Options.Create(new RabbitMqOptions { Host = "127.0.0.1", Port = 1 }),
        Options.Create(new OutboxOptions { BatchSize = batch, MaxBackoffSeconds = backoffCap }),
        new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance, time);

    private static OutboxMessage Row(DateTime created, DateTime next, int attempts = 0) => new()
    {
        Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x", CreatedAtUtc = created, NextAttemptAtUtc = next, Attempts = attempts,
    };

    [Fact]
    public async Task Outbox_ClaimsOldestFirst_AndTreatsExactlyDueRowsAsDue()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(T0);
        var now = T0.UtcDateTime;
        var oldest = Row(now.AddMinutes(-30), now);                       // tam vadesi geldi (== now)
        var newer = Row(now.AddMinutes(-10), now.AddMinutes(-1));
        var future = Row(now.AddMinutes(-40), now.AddMilliseconds(1));   // vadesi gelmedi
        db.OutboxMessages.AddRange(newer, future, oldest);
        await db.SaveChangesAsync();

        var claimed = await Dispatcher(time, batch: 1).ClaimDueAsync(db, CancellationToken.None);

        Assert.Equal(oldest.Id, Assert.Single(claimed).Id); // en eski önce; '==' vade sınırı dahil; gelecek satır yok
        var all = await Dispatcher(time).ClaimDueAsync(db, CancellationToken.None);
        Assert.Equal(new[] { oldest.Id, newer.Id }, all.Select(m => m.Id).ToArray());
        Assert.DoesNotContain(all, m => m.Id == future.Id);
    }

    [Fact]
    public async Task Outbox_BackoffIsCappedAtTheConfiguredMaximum()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(T0);
        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(OutboxPublisher.ProtectorPurpose);
        db.OutboxMessages.Add(Row(T0.UtcDateTime, T0.UtcDateTime, attempts: 10)); // 2^11 = 2048 sn > sınır
        await db.SaveChangesAsync();

        await Dispatcher(time, backoffCap: 60).DispatchPendingAsync(db, protector, CancellationToken.None);

        var row = await db.OutboxMessages.SingleAsync();
        Assert.Equal(11, row.Attempts);
        Assert.Equal(T0.UtcDateTime.AddSeconds(60), row.NextAttemptAtUtc);
        Assert.NotNull(row.LastError);
        Assert.Null(row.AbandonedAtUtc);
    }

    [RabbitMqFact]
    public async Task Outbox_DeliversPersistentJsonMessages_WithABrokerConfirm()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue);
        var (db, services) = NewDb();
        await using var _ = services;
        var provider = services.GetRequiredService<IDataProtectionProvider>();
        var protector = provider.CreateProtector(OutboxPublisher.ProtectorPurpose);
        await new OutboxPublisher(db, provider, new OutboxSignal())
            .PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));
        var dispatcher = new OutboxDispatcher(null!, Options.Create(new RabbitMqOptions
        {
            Host = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, Username = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        }), Options.Create(new OutboxOptions()), new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance);

        Assert.Equal(1, await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));

        var factory = new ConnectionFactory
        {
            HostName = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port,
            UserName = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var got = await channel.BasicGetAsync(RabbitMqOptions.ScanRequestedQueue, autoAck: true);
        Assert.NotNull(got);
        Assert.Equal(DeliveryModes.Persistent, got.BasicProperties.DeliveryMode);
        Assert.Equal("application/json", got.BasicProperties.ContentType);
    }
}
