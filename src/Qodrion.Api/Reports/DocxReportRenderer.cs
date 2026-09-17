using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Reports;

public class DocxReportRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Docx;

    public Task<string> RenderAsync(ReportContentModel model, string outputDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var filePath = Path.Combine(outputDirectory, ReportFileNaming.BuildFileName(model, Format));

        using (var document = WordprocessingDocument.Create(filePath, WordprocessingDocumentType.Document))
        {
            var mainPart = document.AddMainDocumentPart();
            mainPart.Document = new Document();
            var body = mainPart.Document.AppendChild(new Body());

            AppendExecutiveSummary(body, model.ExecutiveSummary);
            AppendTechnicalHealth(body, model.TechnicalHealth);
            AppendFindingsSection(body, "Top Critical Findings", model.CriticalFindings.Findings);
            AppendFindingsSection(body, "Quick Wins", model.QuickWins.Findings);
            AppendRiskHeatmap(body, model.RiskHeatmap);
            AppendFindingsSection(body, "Technical Debt Register", model.TechnicalDebt.Findings);
            AppendRemediationPlan(body, model.RemediationPlan);
            AppendModernizationRoadmap(body, model.ModernizationRoadmap);
            AppendNarrative(body, model.Narrative);
            AppendEvidenceAppendix(body, model.EvidenceAppendix);

            mainPart.Document.Save();
        }

        return Task.FromResult(filePath);
    }

    private static void AppendHeading(Body body, string text) =>
        body.AppendChild(new Paragraph(new Run(new RunProperties(new Bold()), new Text(text))));

    private static void AppendParagraph(Body body, string text) =>
        body.AppendChild(new Paragraph(new Run(new Text(text))));

    private static void AppendExecutiveSummary(Body body, ExecutiveSummarySection s)
    {
        AppendHeading(body, "Executive Summary");
        AppendParagraph(body, $"Project: {s.ProjectName}");
        AppendParagraph(body, $"Scan Run: {s.ScanRunId}");
        AppendParagraph(body, $"Overall Risk Score: {s.OverallRiskScore} ({s.GateResult})");
        AppendParagraph(body, $"Total Findings: {s.TotalFindingCount} (Critical: {s.CriticalFindingCount})");
    }

    private static void AppendTechnicalHealth(Body body, TechnicalHealthSection s)
    {
        AppendHeading(body, "Technical Health Score");
        AppendTable(body,
            ["Factor", "Value"],
            [
                ["Overall Score", s.OverallScore.ToString()],
                ["Severity", s.SeverityFactor.ToString()],
                ["Business Criticality", s.BusinessCriticalityFactor.ToString()],
                ["Blast Radius", s.BlastRadiusFactor.ToString()],
                ["Test Coverage Risk", s.TestCoverageRiskFactor.ToString()],
                ["Confidence", s.ConfidenceFactor.ToString()],
                ["Legacy Obsolescence Index", $"{s.LegacyObsolescenceIndex} ({s.LegacyObsolescenceCategory})"],
            ]);
    }

    private static void AppendFindingsSection(Body body, string title, IReadOnlyList<FindingSummary> findings)
    {
        AppendHeading(body, title);
        if (findings.Count == 0)
        {
            AppendParagraph(body, "No findings.");
            return;
        }

        foreach (var f in findings)
        {
            AppendParagraph(body, $"[{f.Severity}] {f.RuleId} — {f.Title} ({f.FilePath})");
        }
    }

    private static void AppendRiskHeatmap(Body body, RiskHeatmapSection s)
    {
        AppendHeading(body, "Risk Heatmap");
        AppendTable(body,
            ["Category", "Severity", "Count"],
            s.Cells.Select(c => new[] { c.Category, c.Severity, c.Count.ToString() }));
    }

    private static void AppendRemediationPlan(Body body, RemediationPlanSection s)
    {
        AppendHeading(body, "Remediation Plan");
        if (s.Items.Count == 0)
        {
            AppendParagraph(body, "No remediation items.");
            return;
        }

        foreach (var item in s.Items)
        {
            AppendParagraph(body, $"[{item.Severity}] {item.RuleId} — {item.Title}: {item.RemediationHint}");
        }
    }

    private static void AppendModernizationRoadmap(Body body, ModernizationRoadmapSection s)
    {
        AppendHeading(body, "Modernization Roadmap");
        AppendParagraph(body, s.Status switch
        {
            "Generated" => s.RoadmapText!,
            "SkippedNoLegacyFindings" => "No legacy findings — no modernization roadmap needed.",
            _ => "Modernization roadmap could not be generated for this report.",
        });
    }

    private static void AppendNarrative(Body body, NarrativeSection s)
    {
        AppendHeading(body, "Narrative");
        AppendParagraph(body, s.Status switch
        {
            "Generated" => s.NarrativeText!,
            "SkippedNoFindings" => "No findings — no narrative needed.",
            _ => "Narrative could not be generated for this report.",
        });
    }

    private static void AppendEvidenceAppendix(Body body, EvidenceAppendixSection s)
    {
        AppendHeading(body, "Appendix: Evidence");
        AppendTable(body,
            ["Rule ID", "File", "Line", "Evidence Type", "Analyzer"],
            s.Rows.Select(r => new[] { r.RuleId, r.FilePath, $"{r.LineStart}-{r.LineEnd}", r.EvidenceType, r.AnalyzerName }));
    }

    private static void AppendTable(Body body, string[] headers, IEnumerable<string[]> rows)
    {
        var table = new Table();
        table.AppendChild(BuildRow(headers));
        foreach (var row in rows)
        {
            table.AppendChild(BuildRow(row));
        }
        body.AppendChild(table);
    }

    private static TableRow BuildRow(IEnumerable<string> cells)
    {
        var row = new TableRow();
        foreach (var cell in cells)
        {
            row.AppendChild(new TableCell(new Paragraph(new Run(new Text(cell)))));
        }
        return row;
    }
}
