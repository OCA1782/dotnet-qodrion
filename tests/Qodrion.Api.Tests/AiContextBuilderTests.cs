using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiContextBuilderTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task BuildAsync_ProducesMinimalContext_WithRiskScoreData()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret detected.",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
            RemediationHint = "Move secret to a vault; contact admin@example.com for access.",
        };
        var riskScore = new RiskScore
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            OverallScore = 85,
            GateResult = GateResult.Block,
        };

        db.AddRange(tenant, project, scanRun, finding, riskScore);
        await db.SaveChangesAsync();

        var result = await AiContextBuilder.BuildAsync(db, finding.Id);

        Assert.Equal(finding.Id, result.Context.FindingId);
        Assert.Equal("QD-DOTNET-SEC-001", result.Context.RuleId);
        Assert.Equal("Security", result.Context.Category);
        Assert.Equal("Critical", result.Context.Severity);
        Assert.Equal(85, result.Context.OverallRiskScore);
        Assert.Equal("Block", result.Context.GateResult);

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("admin@example.com", result.Context.RedactedRemediationHint);
    }

    [Fact]
    public async Task BuildAsync_WithoutRiskScore_ReturnsNullFactorsSafely()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-DOTNET-ARCH-001",
            Title = "Business logic in controller.",
            Category = FindingCategory.Architecture,
            Severity = FindingSeverity.High,
            Confidence = FindingConfidence.Medium,
            FilePath = "src/HomeController.cs",
            EvidenceType = "syntax-match",
            AnalyzerName = "RoslynArchitectureAnalyzer",
            AnalyzerVersion = "1.0.0",
        };

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();

        var result = await AiContextBuilder.BuildAsync(db, finding.Id);

        Assert.Null(result.Context.OverallRiskScore);
        Assert.Null(result.Context.GateResult);
        Assert.Null(result.Context.RedactedRemediationHint);
        Assert.False(result.RedactionApplied);
    }

    [Fact]
    public async Task BuildAsync_ForUnknownFinding_Throws()
    {
        await using var db = CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AiContextBuilder.BuildAsync(db, Guid.NewGuid()));
    }
}
