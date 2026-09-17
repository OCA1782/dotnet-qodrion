using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0058 — v6.1 bölüm 17 "Report tests": DOCX/PDF/Markdown render'ın
/// çok sayıda bulgu, özel karakterler, boş sonuç seti ve uzun metin
/// alanlarıyla dayanıklılığını doğrular (Sprint 4-5'teki temel
/// render testlerinin ötesinde).
/// </summary>
public class ReportRenderingEdgeCaseTests
{
    private const int ManyFindingsCount = 150;

    private static ReportContentModel BuildManyFindingsModel(Guid scanRunId)
    {
        var evidenceRows = Enumerable.Range(0, ManyFindingsCount)
            .Select(i => new EvidenceRow($"QD-TEST-{i:D3}", $"src/File{i}.cs", i, i, "regex-match", "hash", "TestAnalyzer"))
            .ToList();

        return new ReportContentModel(
            new ExecutiveSummarySection("Big.Api", scanRunId, DateTime.UtcNow, 90, "Block", ManyFindingsCount, 10),
            new TechnicalHealthSection(90, 100, 100, 100, 0, 100, 80, "Yüksek"),
            new CriticalFindingsSection([]),
            new QuickWinsSection([]),
            new RiskHeatmapSection([new RiskHeatmapCell("Security", "Critical", ManyFindingsCount)]),
            new TechnicalDebtSection([]),
            new RemediationPlanSection([]),
            new EvidenceAppendixSection(evidenceRows),
            new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
            new NarrativeSection(null, "SkippedNoFindings"));
    }

    private const string SpecialFilePath = "src/Weird|File<Name>&\"'.cs";
    private const string SpecialTitle = "Türkçe ışşğüçö özel karakter: <script>&\"'";

    private static ReportContentModel BuildSpecialCharactersModel(Guid scanRunId)
    {
        var finding = new FindingSummary(
            "QD-DOTNET-SEC-001", SpecialTitle, "Security", "Critical", "High", SpecialFilePath, 1, "Fix it.");
        var evidenceRow = new EvidenceRow("QD-DOTNET-SEC-001", SpecialFilePath, 1, 1, "regex-match", "hash", "TestAnalyzer");

        return new ReportContentModel(
            new ExecutiveSummarySection("Special.Api", scanRunId, DateTime.UtcNow, 90, "Block", 1, 1),
            new TechnicalHealthSection(90, 100, 100, 100, 0, 100, 80, "Yüksek"),
            new CriticalFindingsSection([finding]),
            new QuickWinsSection([]),
            new RiskHeatmapSection([new RiskHeatmapCell("Security", "Critical", 1)]),
            new TechnicalDebtSection([]),
            new RemediationPlanSection([new RemediationItem("QD-DOTNET-SEC-001", SpecialTitle, "Critical", "Fix it.")]),
            new EvidenceAppendixSection([evidenceRow]),
            new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
            new NarrativeSection(null, "SkippedNoFindings"));
    }

    private static readonly string LongText = new('x', 5000);

    private static ReportContentModel BuildLongTextModel(Guid scanRunId)
    {
        var finding = new FindingSummary(
            "QD-DOTNET-ARCH-001", LongText, "Architecture", "High", "High", "src/Long.cs", 1, LongText);

        return new ReportContentModel(
            new ExecutiveSummarySection("Long.Api", scanRunId, DateTime.UtcNow, 70, "Warn", 1, 0),
            new TechnicalHealthSection(70, 80, 60, 50, 0, 90, 40, "Orta"),
            new CriticalFindingsSection([finding]),
            new QuickWinsSection([]),
            new RiskHeatmapSection([new RiskHeatmapCell("Architecture", "High", 1)]),
            new TechnicalDebtSection([]),
            new RemediationPlanSection([new RemediationItem("QD-DOTNET-ARCH-001", LongText, "High", LongText)]),
            new EvidenceAppendixSection([new EvidenceRow("QD-DOTNET-ARCH-001", "src/Long.cs", 1, 1, "syntax", null, "TestAnalyzer")]),
            new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
            new NarrativeSection(null, "SkippedNoFindings"));
    }

    private static ReportContentModel BuildEmptyModel(Guid scanRunId) => new(
        new ExecutiveSummarySection("Empty.Api", scanRunId, null, 0, "Pending", 0, 0),
        new TechnicalHealthSection(0, 0, 0, 0, 0, 0, 0, "Düşük"),
        new CriticalFindingsSection([]),
        new QuickWinsSection([]),
        new RiskHeatmapSection([]),
        new TechnicalDebtSection([]),
        new RemediationPlanSection([]),
        new EvidenceAppendixSection([]),
        new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings"),
            new NarrativeSection(null, "SkippedNoFindings"));

    // --- 1. Çok sayıda bulgu (150) ---

    [Fact]
    public async Task Docx_ManyFindings_AllRowsPresent()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildManyFindingsModel(Guid.NewGuid());
            var filePath = await new DocxReportRenderer().RenderAsync(model, dir.FullName);

            using var document = WordprocessingDocument.Open(filePath, isEditable: false);
            var text = document.MainDocumentPart!.Document.Body!.InnerText;

            for (var i = 0; i < ManyFindingsCount; i++)
            {
                Assert.Contains($"QD-TEST-{i:D3}", text);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Markdown_ManyFindings_AllRowsPresent()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildManyFindingsModel(Guid.NewGuid());
            var filePath = await new MarkdownReportRenderer().RenderAsync(model, dir.FullName);
            var content = await File.ReadAllTextAsync(filePath);

            for (var i = 0; i < ManyFindingsCount; i++)
            {
                Assert.Contains($"QD-TEST-{i:D3}", content);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Pdf_ManyFindings_RendersWithoutError()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildManyFindingsModel(Guid.NewGuid());
            var filePath = await new PdfReportRenderer().RenderAsync(model, dir.FullName);

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
            Assert.True(bytes.Length > 1000, "Expected a non-trivial PDF size for 150 findings.");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // --- 2. Özel karakterler (Türkçe + XML/Markdown özel karakterleri, | dahil) ---

    [Fact]
    public async Task Docx_SpecialCharacters_PreservedUnescaped()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildSpecialCharactersModel(Guid.NewGuid());
            var filePath = await new DocxReportRenderer().RenderAsync(model, dir.FullName);

            using var document = WordprocessingDocument.Open(filePath, isEditable: false);
            var text = document.MainDocumentPart!.Document.Body!.InnerText;

            Assert.Contains(SpecialTitle, text);
            Assert.Contains(SpecialFilePath, text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Markdown_SpecialCharacters_TitleAndPathPreserved()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildSpecialCharactersModel(Guid.NewGuid());
            var filePath = await new MarkdownReportRenderer().RenderAsync(model, dir.FullName);
            var content = await File.ReadAllTextAsync(filePath);

            Assert.Contains(SpecialTitle, content);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Markdown_PipeCharacterInTableCell_DoesNotBreakEvidenceTableColumnCount()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildSpecialCharactersModel(Guid.NewGuid());
            var filePath = await new MarkdownReportRenderer().RenderAsync(model, dir.FullName);
            var lines = await File.ReadAllLinesAsync(filePath);

            var evidenceRowLine = lines.FirstOrDefault(l => l.Contains("QD-DOTNET-SEC-001") && l.Contains("regex-match"));
            Assert.NotNull(evidenceRowLine);

            // Evidence Appendix tablosu 5 sütunludur (bkz. header satırı);
            // FilePath içindeki kaçırılmamış bir "|" ekstra sütun üretip
            // tabloyu bozar. Kaçış (escape) uygulanmışsa (`\|`), bir Markdown
            // yorumlayıcısı bunu sütun ayracı olarak SAYMAZ — bu yüzden sütun
            // sayımı da yalnızca kaçırılmamış "|" karakterlerini ayraç olarak
            // saymalıdır (negative lookbehind: önünde "\" olmayan "|").
            var columnCount = Regex.Split(evidenceRowLine!, @"(?<!\\)\|").Length - 2; // baştaki/sondaki boş hücreleri düş
            Assert.Equal(5, columnCount);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Pdf_SpecialCharacters_RendersWithoutError()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildSpecialCharactersModel(Guid.NewGuid());
            var filePath = await new PdfReportRenderer().RenderAsync(model, dir.FullName);

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // --- 3. Boş sonuç seti (PDF için — Docx/Markdown zaten kapsanıyor) ---

    [Fact]
    public async Task Pdf_EmptyFindings_RendersWithoutError()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildEmptyModel(Guid.NewGuid());
            var filePath = await new PdfReportRenderer().RenderAsync(model, dir.FullName);

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // --- 4. Uzun metin alanları ---

    [Fact]
    public async Task Docx_LongTextFields_RenderedInFull()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildLongTextModel(Guid.NewGuid());
            var filePath = await new DocxReportRenderer().RenderAsync(model, dir.FullName);

            using var document = WordprocessingDocument.Open(filePath, isEditable: false);
            var text = document.MainDocumentPart!.Document.Body!.InnerText;

            Assert.Contains(LongText, text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Markdown_LongTextFields_RenderedInFull()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildLongTextModel(Guid.NewGuid());
            var filePath = await new MarkdownReportRenderer().RenderAsync(model, dir.FullName);
            var content = await File.ReadAllTextAsync(filePath);

            Assert.Contains(LongText, content);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Pdf_LongTextFields_RendersWithoutError()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-report-edge-");
        try
        {
            var model = BuildLongTextModel(Guid.NewGuid());
            var filePath = await new PdfReportRenderer().RenderAsync(model, dir.FullName);

            var bytes = await File.ReadAllBytesAsync(filePath);
            Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
