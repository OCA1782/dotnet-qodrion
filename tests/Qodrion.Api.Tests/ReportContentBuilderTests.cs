using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Reports;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class ReportContentBuilderTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static Finding MakeFinding(
        string ruleId,
        FindingCategory category,
        FindingSeverity severity,
        FindingConfidence confidence,
        string filePath,
        string? remediationHint = null) => new()
        {
            Id = Guid.NewGuid(),
            RuleId = ruleId,
            Title = $"Finding {ruleId}",
            Category = category,
            Severity = severity,
            Confidence = confidence,
            FilePath = filePath,
            LineStart = 10,
            LineEnd = 12,
            EvidenceType = "regex-match",
            EvidenceHash = "hash",
            AnalyzerName = "TestAnalyzer",
            AnalyzerVersion = "1.0.0",
            RemediationHint = remediationHint,
        };

    [Fact]
    public async Task BuildAsync_WithFullData_PopulatesAllEightSections()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Name = "Sample.Api",
            LocalPathHash = "hash",
            Criticality = ProjectCriticality.High,
        };
        var scanRun = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            Status = ScanStatus.Completed,
            FinishedAtUtc = DateTime.UtcNow,
        };

        var criticalSecurity = MakeFinding("QD-DOTNET-SEC-001", FindingCategory.Security,
            FindingSeverity.Critical, FindingConfidence.High, "src/Settings.cs", "Move secret to a vault.");
        criticalSecurity.ScanRunId = scanRun.Id;

        var legacyFinding = MakeFinding("QD-LEGACY-EOL-001", FindingCategory.Legacy,
            FindingSeverity.Critical, FindingConfidence.High, "src/Legacy.csproj", "Upgrade target framework.");
        legacyFinding.ScanRunId = scanRun.Id;

        var quickWin = MakeFinding("QD-DOTNET-CONFIG-002", FindingCategory.ConfigDependency,
            FindingSeverity.Low, FindingConfidence.High, "appsettings.json");
        quickWin.ScanRunId = scanRun.Id;

        var riskScore = new RiskScore
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            OverallScore = 82,
            GateResult = GateResult.Block,
            FactorsJson = JsonSerializer.Serialize(new RiskFactorBreakdown(100, 75, 60, 0, 100, 55)),
        };

        db.AddRange(tenant, project, scanRun, criticalSecurity, legacyFinding, quickWin, riskScore);
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id);

        Assert.Equal("Sample.Api", model.ExecutiveSummary.ProjectName);
        Assert.Equal(82, model.ExecutiveSummary.OverallRiskScore);
        Assert.Equal("Block", model.ExecutiveSummary.GateResult);
        Assert.Equal(3, model.ExecutiveSummary.TotalFindingCount);
        Assert.Equal(2, model.ExecutiveSummary.CriticalFindingCount);

        Assert.Equal(82, model.TechnicalHealth.OverallScore);
        Assert.Equal(55, model.TechnicalHealth.LegacyObsolescenceIndex);
        Assert.Equal("Yüksek", model.TechnicalHealth.LegacyObsolescenceCategory);

        Assert.Equal(2, model.CriticalFindings.Findings.Count);
        Assert.Contains(model.CriticalFindings.Findings, f => f.RuleId == "QD-DOTNET-SEC-001");

        var win = Assert.Single(model.QuickWins.Findings);
        Assert.Equal("QD-DOTNET-CONFIG-002", win.RuleId);

        Assert.NotEmpty(model.RiskHeatmap.Cells);
        Assert.Contains(model.RiskHeatmap.Cells, c => c.Category == "Security" && c.Severity == "Critical" && c.Count == 1);

        var debtFinding = Assert.Single(model.TechnicalDebt.Findings);
        Assert.Equal("QD-LEGACY-EOL-001", debtFinding.RuleId);

        Assert.Equal(2, model.RemediationPlan.Items.Count);

        Assert.Equal(3, model.EvidenceAppendix.Rows.Count);
    }

    [Fact]
    public async Task BuildAsync_WithNoFindingsOrRiskScore_ReturnsSafeEmptyModel()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Empty.Api", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id);

        Assert.Equal(0, model.ExecutiveSummary.OverallRiskScore);
        Assert.Equal("Pending", model.ExecutiveSummary.GateResult);
        Assert.Equal(0, model.ExecutiveSummary.TotalFindingCount);
        Assert.Empty(model.CriticalFindings.Findings);
        Assert.Empty(model.QuickWins.Findings);
        Assert.Empty(model.RiskHeatmap.Cells);
        Assert.Empty(model.TechnicalDebt.Findings);
        Assert.Empty(model.RemediationPlan.Items);
        Assert.Empty(model.EvidenceAppendix.Rows);
        Assert.Equal("Düşük", model.TechnicalHealth.LegacyObsolescenceCategory);
    }

    [Fact]
    public async Task BuildAsync_ForUnknownScanRun_Throws()
    {
        await using var db = CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ReportContentBuilder.BuildAsync(db, Guid.NewGuid()));
    }
}
