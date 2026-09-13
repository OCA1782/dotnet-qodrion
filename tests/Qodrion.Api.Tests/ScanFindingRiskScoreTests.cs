using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class ScanFindingRiskScoreTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task ScanRun_Finding_RiskScore_Relationships_PersistAndLoadCorrectly()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Name = "Sample.Api",
            LocalPathHash = "hash-123",
        };
        var scanRun = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            Status = ScanStatus.Completed,
            Profile = "Full",
            StartedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            FinishedAtUtc = DateTime.UtcNow,
        };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "SEC-001",
            Title = "Hardcoded secret detected",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Api/appsettings.json",
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };
        var riskScore = new RiskScore
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            OverallScore = 82,
            GateResult = GateResult.Block,
        };

        db.AddRange(tenant, project, scanRun, finding, riskScore);
        await db.SaveChangesAsync();

        var reloadedScanRun = await db.ScanRuns
            .AsNoTracking()
            .Include(s => s.Project)
            .Include(s => s.Findings)
            .Include(s => s.RiskScore)
            .SingleAsync(s => s.Id == scanRun.Id);

        Assert.Equal(project.Id, reloadedScanRun.Project!.Id);
        Assert.Equal(ScanStatus.Completed, reloadedScanRun.Status);

        var reloadedFinding = Assert.Single(reloadedScanRun.Findings);
        Assert.Equal("SEC-001", reloadedFinding.RuleId);
        Assert.Equal(FindingSeverity.Critical, reloadedFinding.Severity);
        Assert.Equal(FindingLifecycleStatus.Open, reloadedFinding.LifecycleStatus);

        Assert.NotNull(reloadedScanRun.RiskScore);
        Assert.Equal(82, reloadedScanRun.RiskScore!.OverallScore);
        Assert.Equal(GateResult.Block, reloadedScanRun.RiskScore!.GateResult);
    }

    [Fact]
    public async Task DeletingScanRun_CascadesToFindingsAndRiskScore()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Name = "Sample.Api",
            LocalPathHash = "hash-456",
        };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "SEC-002",
            Title = "Outdated dependency",
            FilePath = "src/Api/Api.csproj",
            EvidenceType = "package-version",
            AnalyzerName = "NuGetDependencyAnalyzer",
            AnalyzerVersion = "1.0.0",
        };
        var riskScore = new RiskScore { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, OverallScore = 10 };

        db.AddRange(tenant, project, scanRun, finding, riskScore);
        await db.SaveChangesAsync();

        db.ScanRuns.Remove(scanRun);
        await db.SaveChangesAsync();

        Assert.Empty(db.Findings);
        Assert.Empty(db.RiskScores);
    }
}
