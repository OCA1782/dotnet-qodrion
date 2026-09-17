using DocumentFormat.OpenXml.Packaging;
using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

public class DocxReportRendererTests
{
    private static ReportContentModel BuildFixtureModel(Guid scanRunId) => new(
        new ExecutiveSummarySection("Sample.Api", scanRunId, DateTime.UtcNow, 82, "Block", 3, 2),
        new TechnicalHealthSection(82, 100, 75, 60, 0, 100, 55, "Yüksek"),
        new CriticalFindingsSection([new FindingSummary("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "High", "src/Settings.cs", 10, "Move to vault.")]),
        new QuickWinsSection([]),
        new RiskHeatmapSection([new RiskHeatmapCell("Security", "Critical", 1)]),
        new TechnicalDebtSection([]),
        new RemediationPlanSection([new RemediationItem("QD-DOTNET-SEC-001", "Hardcoded secret", "Critical", "Move to vault.")]),
        new EvidenceAppendixSection([new EvidenceRow("QD-DOTNET-SEC-001", "src/Settings.cs", 10, 10, "regex-match", "hash", "GitleaksSecretScanner")]),
        new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
        new NarrativeSection("Overall, this scan surfaced a critical hardcoded secret.", "Generated"));

    [Fact]
    public async Task RenderAsync_ProducesValidDocxContainingAllEightSections()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-docx-");
        try
        {
            var renderer = new DocxReportRenderer();
            var model = BuildFixtureModel(Guid.NewGuid());

            var filePath = await renderer.RenderAsync(model, dir.FullName);

            Assert.True(File.Exists(filePath));
            Assert.EndsWith(".docx", filePath);

            using var document = WordprocessingDocument.Open(filePath, isEditable: false);
            var text = document.MainDocumentPart!.Document.Body!.InnerText;

            Assert.Contains("Executive Summary", text);
            Assert.Contains("Sample.Api", text);
            Assert.Contains("Technical Health Score", text);
            Assert.Contains("Top Critical Findings", text);
            Assert.Contains("QD-DOTNET-SEC-001", text);
            Assert.Contains("Risk Heatmap", text);
            Assert.Contains("Remediation Plan", text);
            Assert.Contains("Move to vault.", text);
            Assert.Contains("Narrative", text);
            Assert.Contains("critical hardcoded secret", text);
            Assert.Contains("Appendix: Evidence", text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RenderAsync_WithEmptySections_ProducesValidDocx()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-docx-");
        try
        {
            var renderer = new DocxReportRenderer();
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

            using var document = WordprocessingDocument.Open(filePath, isEditable: false);
            var text = document.MainDocumentPart!.Document.Body!.InnerText;

            Assert.Contains("No findings.", text);
            Assert.Contains("No remediation items.", text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
