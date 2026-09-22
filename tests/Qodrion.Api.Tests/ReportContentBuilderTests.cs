using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Reports;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class ReportContentBuilderTests
{
    /// <summary>Legacy bulgusu olmayan senaryolarda çağrılmaması gereken bir sağlayıcı — çağrılırsa test fail eder.</summary>
    private sealed class UnreachableAiProvider : IAiProvider
    {
        public Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("IAiProvider must not be called when there are no Legacy findings.");
    }

    private sealed class ThrowingAiProvider : IAiProvider
    {
        public Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated provider failure");
    }

    private sealed class CallCountingAiProvider(IAiProvider inner) : IAiProvider
    {
        public int CallCount { get; private set; }

        public async Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return await inner.CompleteAsync(prompt, cancellationToken);
        }
    }

    /// <summary>QODR-0109 — testler bir tenant config'i olmadan hep aynı sabit provider'ı döner.</summary>
    private sealed class FixedAiProviderResolver(IAiProvider provider) : IAiProviderResolver
    {
        public Task<IAiProvider> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(provider);
    }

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

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(new StubAiProvider()), NullLogger.Instance);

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

        Assert.True(model.ModernizationRoadmap.HasLegacyFindings);
        Assert.Equal("Generated", model.ModernizationRoadmap.Status);
        Assert.Contains("QD-LEGACY-EOL-001", model.ModernizationRoadmap.RoadmapText);

        Assert.Equal("Generated", model.Narrative.Status);
        Assert.NotNull(model.Narrative.NarrativeText);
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

        // No Legacy findings at all — UnreachableAiProvider proves no AI call happens.
        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(new UnreachableAiProvider()), NullLogger.Instance);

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

        Assert.False(model.ModernizationRoadmap.HasLegacyFindings);
        Assert.Equal("SkippedNoLegacyFindings", model.ModernizationRoadmap.Status);
        Assert.Null(model.ModernizationRoadmap.RoadmapText);

        Assert.Equal("SkippedNoFindings", model.Narrative.Status);
        Assert.Null(model.Narrative.NarrativeText);
    }

    [Fact]
    public async Task BuildAsync_ForUnknownScanRun_Throws()
    {
        await using var db = CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ReportContentBuilder.BuildAsync(db, Guid.NewGuid(), new FixedAiProviderResolver(new UnreachableAiProvider()), NullLogger.Instance));
    }

    [Fact]
    public async Task BuildAsync_WithLegacyFindings_CallsAiProviderOnceForRoadmapAndOnceForNarrative()
    {
        // QODR-0092 — BuildAsync now calls the provider twice for a Legacy
        // finding: once for ModernizationRoadmap (Legacy-only scope) and
        // once for Narrative (all-findings scope). Before QODR-0092 this
        // asserted exactly 1 call (Roadmap only).
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample.Api", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        var legacyFinding = MakeFinding("QD-LEGACY-EOL-001", FindingCategory.Legacy,
            FindingSeverity.Critical, FindingConfidence.High, "src/Legacy.csproj");
        legacyFinding.ScanRunId = scanRun.Id;

        db.AddRange(tenant, project, scanRun, legacyFinding);
        await db.SaveChangesAsync();

        var countingProvider = new CallCountingAiProvider(new StubAiProvider());
        await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(countingProvider), NullLogger.Instance);

        Assert.Equal(2, countingProvider.CallCount);
    }

    [Fact]
    public async Task BuildAsync_WithNonLegacyFindingsOnly_SkipsRoadmapButStillGeneratesNarrative()
    {
        // Proves Narrative's broader scope (all findings) vs Roadmap's
        // narrower scope (Legacy-only) — the key difference from QODR-0079.
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample.Api", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        var securityFinding = MakeFinding("QD-DOTNET-SEC-001", FindingCategory.Security,
            FindingSeverity.Critical, FindingConfidence.High, "src/Settings.cs");
        securityFinding.ScanRunId = scanRun.Id;

        db.AddRange(tenant, project, scanRun, securityFinding);
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(new StubAiProvider()), NullLogger.Instance);

        Assert.Equal("SkippedNoLegacyFindings", model.ModernizationRoadmap.Status);
        Assert.Equal("Generated", model.Narrative.Status);
        Assert.Contains("QD-DOTNET-SEC-001", model.Narrative.NarrativeText);
    }

    [Fact]
    public async Task BuildAsync_NarrativeWithEmailInFilePath_IsRedactedInEmbeddedText()
    {
        // Mirrors AiEndpointsTests' GenerateReportNarrative redaction test —
        // FilePath is not passed through RedactionMiddleware in
        // AiContextBuilder, so an email there reaches the prompt/stub
        // response unredacted until the outbound RedactionMiddleware
        // (QODR-0072) catches it. Proves the report-embedded narrative
        // goes through the same second redaction layer.
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample.Api", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        var finding = MakeFinding("QD-DOTNET-SEC-001", FindingCategory.Security,
            FindingSeverity.Critical, FindingConfidence.High, "src/admin@example.com/Settings.cs");
        finding.ScanRunId = scanRun.Id;

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(new StubAiProvider()), NullLogger.Instance);

        Assert.Equal("Generated", model.Narrative.Status);
        Assert.DoesNotContain("admin@example.com", model.Narrative.NarrativeText);
        Assert.Contains("[REDACTED]", model.Narrative.NarrativeText);
    }

    [Fact]
    public async Task BuildAsync_WhenAiProviderThrows_ReportStillBuildsWithGenerationFailedStatus()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample.Api", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        var legacyFinding = MakeFinding("QD-LEGACY-EOL-001", FindingCategory.Legacy,
            FindingSeverity.Critical, FindingConfidence.High, "src/Legacy.csproj");
        legacyFinding.ScanRunId = scanRun.Id;

        db.AddRange(tenant, project, scanRun, legacyFinding);
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanRun.Id, new FixedAiProviderResolver(new ThrowingAiProvider()), NullLogger.Instance);

        Assert.True(model.ModernizationRoadmap.HasLegacyFindings);
        Assert.Equal("GenerationFailed", model.ModernizationRoadmap.Status);
        Assert.Null(model.ModernizationRoadmap.RoadmapText);

        Assert.Equal("GenerationFailed", model.Narrative.Status);
        Assert.Null(model.Narrative.NarrativeText);

        // The rest of the report is unaffected by the AI failure.
        Assert.Single(model.TechnicalDebt.Findings);
    }
}
