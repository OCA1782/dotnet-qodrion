using Qodrion.Api.Data.Entities;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Qodrion.Api.Reports;

public class PdfReportRenderer : IReportRenderer
{
    static PdfReportRenderer()
    {
        // Kişisel/küçük ölçekli kullanım için ücretsiz Community lisansı
        // (bkz. QODR-0031 mimari kararı). Program.cs'te de ayarlanır;
        // burada statik ctor'da tekrar ayarlanması, renderer'ın Program.cs
        // olmadan (ör. birim testlerde) doğrudan kullanılabilmesini sağlar.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public ReportFormat Format => ReportFormat.Pdf;

    public Task<string> RenderAsync(ReportContentModel model, string outputDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var filePath = Path.Combine(outputDirectory, ReportFileNaming.BuildFileName(model, Format));

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Margin(30);
                page.Content().Column(column =>
                {
                    column.Spacing(8);

                    AppendExecutiveSummary(column, model.ExecutiveSummary);
                    AppendTechnicalHealth(column, model.TechnicalHealth);
                    AppendFindingsSection(column, "Top Critical Findings", model.CriticalFindings.Findings);
                    AppendFindingsSection(column, "Quick Wins", model.QuickWins.Findings);
                    AppendRiskHeatmap(column, model.RiskHeatmap);
                    AppendFindingsSection(column, "Technical Debt Register", model.TechnicalDebt.Findings);
                    AppendRemediationPlan(column, model.RemediationPlan);
                    AppendModernizationRoadmap(column, model.ModernizationRoadmap);
                    AppendNarrative(column, model.Narrative);
                    AppendEvidenceAppendix(column, model.EvidenceAppendix);
                });
            });
        });

        document.GeneratePdf(filePath);
        return Task.FromResult(filePath);
    }

    private static void AppendHeading(QuestPDF.Fluent.ColumnDescriptor column, string text) =>
        column.Item().Text(text).Bold().FontSize(16);

    private static void AppendExecutiveSummary(QuestPDF.Fluent.ColumnDescriptor column, ExecutiveSummarySection s)
    {
        AppendHeading(column, "Executive Summary");
        column.Item().Text($"Project: {s.ProjectName}");
        column.Item().Text($"Overall Risk Score: {s.OverallRiskScore} ({s.GateResult})");
        column.Item().Text($"Total Findings: {s.TotalFindingCount} (Critical: {s.CriticalFindingCount})");
    }

    private static void AppendTechnicalHealth(QuestPDF.Fluent.ColumnDescriptor column, TechnicalHealthSection s)
    {
        AppendHeading(column, "Technical Health Score");
        column.Item().Text($"Overall: {s.OverallScore} | Severity: {s.SeverityFactor} | Business Criticality: {s.BusinessCriticalityFactor}");
        column.Item().Text($"Blast Radius: {s.BlastRadiusFactor} | Test Coverage Risk: {s.TestCoverageRiskFactor} | Confidence: {s.ConfidenceFactor}");
        column.Item().Text($"Legacy Obsolescence Index: {s.LegacyObsolescenceIndex} ({s.LegacyObsolescenceCategory})");
    }

    private static void AppendFindingsSection(QuestPDF.Fluent.ColumnDescriptor column, string title, IReadOnlyList<FindingSummary> findings)
    {
        AppendHeading(column, title);
        if (findings.Count == 0)
        {
            column.Item().Text("No findings.");
            return;
        }

        foreach (var f in findings)
        {
            column.Item().Text($"[{f.Severity}] {f.RuleId} — {f.Title} ({f.FilePath})");
        }
    }

    private static void AppendRiskHeatmap(QuestPDF.Fluent.ColumnDescriptor column, RiskHeatmapSection s)
    {
        AppendHeading(column, "Risk Heatmap");
        if (s.Cells.Count == 0)
        {
            column.Item().Text("No data.");
            return;
        }

        foreach (var cell in s.Cells)
        {
            column.Item().Text($"{cell.Category} / {cell.Severity}: {cell.Count}");
        }
    }

    private static void AppendRemediationPlan(QuestPDF.Fluent.ColumnDescriptor column, RemediationPlanSection s)
    {
        AppendHeading(column, "Remediation Plan");
        if (s.Items.Count == 0)
        {
            column.Item().Text("No remediation items.");
            return;
        }

        foreach (var item in s.Items)
        {
            column.Item().Text($"[{item.Severity}] {item.RuleId} — {item.Title}: {item.RemediationHint}");
        }
    }

    private static void AppendModernizationRoadmap(QuestPDF.Fluent.ColumnDescriptor column, ModernizationRoadmapSection s)
    {
        AppendHeading(column, "Modernization Roadmap");
        column.Item().Text(s.Status switch
        {
            "Generated" => s.RoadmapText!,
            "SkippedNoLegacyFindings" => "No legacy findings — no modernization roadmap needed.",
            _ => "Modernization roadmap could not be generated for this report.",
        });
    }

    private static void AppendNarrative(QuestPDF.Fluent.ColumnDescriptor column, NarrativeSection s)
    {
        AppendHeading(column, "Narrative");
        column.Item().Text(s.Status switch
        {
            "Generated" => s.NarrativeText!,
            "SkippedNoFindings" => "No findings — no narrative needed.",
            _ => "Narrative could not be generated for this report.",
        });
    }

    private static void AppendEvidenceAppendix(QuestPDF.Fluent.ColumnDescriptor column, EvidenceAppendixSection s)
    {
        AppendHeading(column, "Appendix: Evidence");
        if (s.Rows.Count == 0)
        {
            column.Item().Text("No evidence.");
            return;
        }

        foreach (var row in s.Rows)
        {
            column.Item().Text($"{row.RuleId} | {row.FilePath} | {row.LineStart}-{row.LineEnd} | {row.EvidenceType} | {row.AnalyzerName}");
        }
    }
}
