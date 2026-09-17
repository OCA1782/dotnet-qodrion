using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

public class MarkdownReportRendererTests
{
    private static ReportContentModel BuildFixtureModel(Guid scanRunId) => new(
        new ExecutiveSummarySection("Sample.Api", scanRunId, DateTime.UtcNow, 82, "Block", 3, 2),
        new TechnicalHealthSection(82, 100, 75, 60, 0, 100, 55, "Yüksek"),
        new CriticalFindingsSection([new FindingSummary("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "High", "src/Settings.cs", 10, "Move to vault.")]),
        new QuickWinsSection([new FindingSummary("QD-DOTNET-CONFIG-002", "Debug flag", "ConfigDependency", "Low", "High", "appsettings.json", null, null)]),
        new RiskHeatmapSection([new RiskHeatmapCell("Security", "Critical", 1)]),
        new TechnicalDebtSection([new FindingSummary("QD-LEGACY-EOL-001", "EOL framework", "Legacy", "Critical", "High", "Legacy.csproj", null, "Upgrade target framework.")]),
        new RemediationPlanSection([new RemediationItem("QD-DOTNET-SEC-001", "Hardcoded secret", "Critical", "Move to vault.")]),
        new EvidenceAppendixSection([new EvidenceRow("QD-DOTNET-SEC-001", "src/Settings.cs", 10, 10, "regex-match", "hash", "GitleaksSecretScanner")]),
        new ModernizationRoadmapSection(true, "1. Upgrade the target framework first.", "Generated"),
        new NarrativeSection("Overall, this scan surfaced a critical hardcoded secret.", "Generated"));

    [Fact]
    public async Task RenderAsync_WritesFileContainingAllEightSections()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-md-");
        try
        {
            var renderer = new MarkdownReportRenderer();
            var model = BuildFixtureModel(Guid.NewGuid());

            var filePath = await renderer.RenderAsync(model, dir.FullName);

            Assert.True(File.Exists(filePath));
            Assert.EndsWith(".md", filePath);

            var content = await File.ReadAllTextAsync(filePath);
            Assert.Contains("# Executive Summary", content);
            Assert.Contains("Sample.Api", content);
            Assert.Contains("# Technical Health Score", content);
            Assert.Contains("# Top Critical Findings", content);
            Assert.Contains("QD-DOTNET-SEC-001", content);
            Assert.Contains("# Quick Wins", content);
            Assert.Contains("# Risk Heatmap", content);
            Assert.Contains("# Technical Debt Register", content);
            Assert.Contains("# Remediation Plan", content);
            Assert.Contains("Move to vault.", content);
            Assert.Contains("# Modernization Roadmap", content);
            Assert.Contains("Upgrade the target framework first.", content);
            Assert.Contains("# Narrative", content);
            Assert.Contains("critical hardcoded secret", content);
            Assert.Contains("# Appendix: Evidence", content);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RenderAsync_WithEmptySections_DoesNotThrow()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-md-");
        try
        {
            var renderer = new MarkdownReportRenderer();
            var model = new ReportContentModel(
                new ExecutiveSummarySection("Empty.Api", Guid.NewGuid(), null, 0, "Pending", 0, 0),
                new TechnicalHealthSection(0, 0, 0, 0, 0, 0, 0, "Düşük"),
                new CriticalFindingsSection([]),
                new QuickWinsSection([]),
                new RiskHeatmapSection([]),
                new TechnicalDebtSection([]),
                new RemediationPlanSection([]),
                new EvidenceAppendixSection([]),
                new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
                new NarrativeSection(null, "SkippedNoFindings"));

            var filePath = await renderer.RenderAsync(model, dir.FullName);
            var content = await File.ReadAllTextAsync(filePath);

            Assert.Contains("_No findings._", content);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
