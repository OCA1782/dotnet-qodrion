using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QuestPDF metin çıkarma (extraction) API'si sunmadığından ve test
/// projesine bir PDF parser bağımlılığı eklemek bu görevin (QODR-0058)
/// kapsamı dışında tutulduğundan, buradaki testler yapısal doğrulama
/// (geçerli PDF header'ı, makul dosya boyutu, exception atılmaması)
/// ile sınırlıdır — metin içeriği doğrulaması DOCX/Markdown
/// testlerinde yapılır (bkz. `DocxReportRendererTests`,
/// `MarkdownReportRendererTests`, `ReportRenderingEdgeCaseTests`).
/// </summary>
public class PdfReportRendererTests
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
    public async Task RenderAsync_ProducesValidPdf()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-pdf-");
        try
        {
            var renderer = new PdfReportRenderer();
            var model = BuildFixtureModel(Guid.NewGuid());

            var filePath = await renderer.RenderAsync(model, dir.FullName);

            Assert.True(File.Exists(filePath));
            Assert.EndsWith(".pdf", filePath);

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
            Assert.True(bytes.Length > 100);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RenderAsync_WithEmptySections_ProducesValidPdf()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-pdf-");
        try
        {
            var renderer = new PdfReportRenderer();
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

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
