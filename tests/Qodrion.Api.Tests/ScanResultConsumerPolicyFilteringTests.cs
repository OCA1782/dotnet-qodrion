using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class ScanResultConsumerPolicyFilteringTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<(Guid tenantId, Guid projectId)> SeedTenantAndProjectAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        db.AddRange(tenant, project);
        await db.SaveChangesAsync();
        return (tenant.Id, project.Id);
    }

    private static async Task DisableRuleAsync(QodrionDbContext db, Guid tenantId, string ruleId)
    {
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Test Pack", Version = "1.0", IsActive = true };
        var rule = new PolicyRule
        {
            Id = Guid.NewGuid(),
            PolicyPackId = pack.Id,
            RuleId = ruleId,
            RuleJson = "{}",
            IsEnabled = false,
            DisabledReason = "Test",
            DisabledAtUtc = DateTime.UtcNow,
        };

        db.AddRange(pack, rule);
        await db.SaveChangesAsync();
    }

    private static ScanFindingMessage MakeFindingMessage(string ruleId, string category, string severity, string confidence, string filePath) =>
        new(ruleId, $"Finding {ruleId}", category, severity, confidence, filePath, 1, 1, "test", null, "TestAnalyzer", "1.0.0", null);

    [Fact]
    public async Task HandleMessageAsync_FiltersOutFindingsForDisabledRules()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        await DisableRuleAsync(db, tenantId, "QD-DOTNET-SEC-001");

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/Settings.cs"),
            MakeFindingMessage("QD-DOTNET-ARCH-001", "Architecture", "High", "High", "src/Controller.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var persisted = await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync();
        var persistedRule = Assert.Single(persisted);
        Assert.Equal("QD-DOTNET-ARCH-001", persistedRule.RuleId);

        var reloadedScanRun = await db.ScanRuns.FindAsync(scanRun.Id);
        using var summary = JsonDocument.Parse(reloadedScanRun!.ScoreSummaryJson!);
        Assert.Equal(1, summary.RootElement.GetProperty("findingCount").GetInt32());
        Assert.Equal(1, summary.RootElement.GetProperty("filteredByPolicyCount").GetInt32());
    }

    [Fact]
    public async Task HandleMessageAsync_RiskScoreExcludesDisabledRuleFindings()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        await DisableRuleAsync(db, tenantId, "QD-DOTNET-SEC-001");

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        // Only a Critical+Security finding, but for a disabled rule — should
        // be fully filtered out, leaving zero findings and a Pass gate.
        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/Settings.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var riskScore = await db.RiskScores.SingleAsync(r => r.ScanRunId == scanRun.Id);
        Assert.Equal(0, riskScore.OverallScore);
        Assert.Equal(GateResult.Pass, riskScore.GateResult);
        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_DoesNotAffectFindingsFromEarlierScans()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);

        var earlierScanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var earlierFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = earlierScanRun.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Pre-existing finding",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Old.cs",
            EvidenceType = "test",
            AnalyzerName = "TestAnalyzer",
            AnalyzerVersion = "1.0.0",
        };
        db.AddRange(earlierScanRun, earlierFinding);
        await db.SaveChangesAsync();

        // Now disable the rule after the earlier finding already exists.
        await DisableRuleAsync(db, tenantId, "QD-DOTNET-SEC-001");

        var newScanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(newScanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(newScanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/New.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        // The earlier finding is untouched (not retroactively removed).
        var reloadedEarlier = await db.Findings.FindAsync(earlierFinding.Id);
        Assert.NotNull(reloadedEarlier);
        Assert.Equal("Pre-existing finding", reloadedEarlier!.Title);

        // The new scan produced no findings for the now-disabled rule.
        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == newScanRun.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_RawAnalyzerOutput_ContainsAllFindings_EvenPolicyFilteredOnes()
    {
        // QODR-0119 — `RawAnalyzerOutput`, Policy Lite'ın filtrelediği
        // bulguları da içermeli (Worker'ın gönderdiği TAM liste); bu,
        // "kural devre dışıyken bulgu hiç tespit edilmedi mi, yoksa
        // tespit edilip filtrelendi mi" sorusunu doğrulanabilir kılar.
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        await DisableRuleAsync(db, tenantId, "QD-DOTNET-SEC-001");

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/Settings.cs"),
            MakeFindingMessage("QD-DOTNET-ARCH-001", "Architecture", "High", "High", "src/Controller.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var rawOutput = await db.RawAnalyzerOutputs.SingleAsync(r => r.ScanRunId == scanRun.Id);
        Assert.Equal(tenantId, rawOutput.TenantId);
        Assert.Contains("QD-DOTNET-SEC-001", rawOutput.RawFindingsJson);
        Assert.Contains("QD-DOTNET-ARCH-001", rawOutput.RawFindingsJson);

        // Persisted Finding tablosunda ise yalnızca filtrelenmemiş bulgu var.
        var persisted = Assert.Single(await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Equal("QD-DOTNET-ARCH-001", persisted.RuleId);
    }

    [Fact]
    public async Task HandleMessageAsync_NoFindings_DoesNotCreateRawAnalyzerOutputRow()
    {
        await using var db = CreateContext();
        var (_, projectId) = await SeedTenantAndProjectAsync(db);

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null, []);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.False(await db.RawAnalyzerOutputs.AnyAsync(r => r.ScanRunId == scanRun.Id));
    }

    // QODR-0155 — bu sorgu daha önce tenant'a bakmıyordu: bir tenant'ın
    // devre dışı bıraktığı kural, TÜM tenant'ların bulgularını filtreliyordu.
    [Fact]
    public async Task HandleMessageAsync_DisabledRuleInOtherTenant_DoesNotFilterThisTenantsFindings()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);

        var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
        db.Add(otherTenant);
        await db.SaveChangesAsync();
        await DisableRuleAsync(db, otherTenant.Id, "QD-DOTNET-SEC-001");

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/Settings.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var persisted = Assert.Single(await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Equal("QD-DOTNET-SEC-001", persisted.RuleId);
    }

    [Fact]
    public async Task HandleMessageAsync_WhenRuleIsReEnabled_FindingsArePersistedAgain()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        await DisableRuleAsync(db, tenantId, "QD-DOTNET-SEC-001");

        var rule = await db.PolicyRules.SingleAsync(r => r.RuleId == "QD-DOTNET-SEC-001");
        rule.IsEnabled = true;
        rule.DisabledReason = null;
        rule.DisabledAtUtc = null;
        await db.SaveChangesAsync();

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "Security", "Critical", "High", "src/Settings.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var persisted = Assert.Single(await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Equal("QD-DOTNET-SEC-001", persisted.RuleId);
    }
}
