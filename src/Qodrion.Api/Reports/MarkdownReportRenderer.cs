using System.Text;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Reports;

public class MarkdownReportRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Markdown;

    public async Task<string> RenderAsync(ReportContentModel model, string outputDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var filePath = Path.Combine(outputDirectory, ReportFileNaming.BuildFileName(model, Format));

        var sb = new StringBuilder();
        AppendExecutiveSummary(sb, model.ExecutiveSummary);
        AppendTechnicalHealth(sb, model.TechnicalHealth);
        AppendFindingsSection(sb, "Top Critical Findings", model.CriticalFindings.Findings);
        AppendFindingsSection(sb, "Quick Wins", model.QuickWins.Findings);
        AppendRiskHeatmap(sb, model.RiskHeatmap);
        AppendFindingsSection(sb, "Technical Debt Register", model.TechnicalDebt.Findings);
        AppendRemediationPlan(sb, model.RemediationPlan);
        AppendModernizationRoadmap(sb, model.ModernizationRoadmap);
        AppendNarrative(sb, model.Narrative);
        AppendEvidenceAppendix(sb, model.EvidenceAppendix);

        await File.WriteAllTextAsync(filePath, sb.ToString(), cancellationToken);
        return filePath;
    }

    private static void AppendExecutiveSummary(StringBuilder sb, ExecutiveSummarySection s)
    {
        sb.AppendLine("# Executive Summary");
        sb.AppendLine();
        sb.AppendLine($"- **Project:** {s.ProjectName}");
        sb.AppendLine($"- **Scan Run:** {s.ScanRunId}");
        sb.AppendLine($"- **Completed:** {s.ScanCompletedAtUtc?.ToString("u") ?? "N/A"}");
        sb.AppendLine($"- **Overall Risk Score:** {s.OverallRiskScore} ({s.GateResult})");
        sb.AppendLine($"- **Total Findings:** {s.TotalFindingCount} (Critical: {s.CriticalFindingCount})");
        sb.AppendLine();
    }

    private static void AppendTechnicalHealth(StringBuilder sb, TechnicalHealthSection s)
    {
        sb.AppendLine("# Technical Health Score");
        sb.AppendLine();
        sb.AppendLine("| Factor | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Overall Score | {s.OverallScore} |");
        sb.AppendLine($"| Severity | {s.SeverityFactor} |");
        sb.AppendLine($"| Business Criticality | {s.BusinessCriticalityFactor} |");
        sb.AppendLine($"| Blast Radius | {s.BlastRadiusFactor} |");
        sb.AppendLine($"| Test Coverage Risk | {s.TestCoverageRiskFactor} |");
        sb.AppendLine($"| Confidence | {s.ConfidenceFactor} |");
        sb.AppendLine($"| Legacy Obsolescence Index | {s.LegacyObsolescenceIndex} ({s.LegacyObsolescenceCategory}) |");
        sb.AppendLine();
    }

    private static void AppendFindingsSection(StringBuilder sb, string title, IReadOnlyList<FindingSummary> findings)
    {
        sb.AppendLine($"# {title}");
        sb.AppendLine();
        if (findings.Count == 0)
        {
            sb.AppendLine("_No findings._");
            sb.AppendLine();
            return;
        }

        foreach (var f in findings)
        {
            sb.AppendLine($"- **[{f.Severity}] {f.RuleId}** — {f.Title} (`{f.FilePath}`)");
        }
        sb.AppendLine();
    }

    private static void AppendRiskHeatmap(StringBuilder sb, RiskHeatmapSection s)
    {
        sb.AppendLine("# Risk Heatmap");
        sb.AppendLine();
        sb.AppendLine("| Category | Severity | Count |");
        sb.AppendLine("|---|---|---|");
        foreach (var cell in s.Cells)
        {
            sb.AppendLine($"| {EscapeTableCell(cell.Category)} | {EscapeTableCell(cell.Severity)} | {cell.Count} |");
        }
        sb.AppendLine();
    }

    private static void AppendRemediationPlan(StringBuilder sb, RemediationPlanSection s)
    {
        sb.AppendLine("# Remediation Plan");
        sb.AppendLine();
        if (s.Items.Count == 0)
        {
            sb.AppendLine("_No remediation items._");
            sb.AppendLine();
            return;
        }

        foreach (var item in s.Items)
        {
            sb.AppendLine($"- **[{item.Severity}] {item.RuleId}** — {item.Title}: {item.RemediationHint}");
        }
        sb.AppendLine();
    }

    private static void AppendModernizationRoadmap(StringBuilder sb, ModernizationRoadmapSection s)
    {
        sb.AppendLine("# Modernization Roadmap");
        sb.AppendLine();
        sb.AppendLine(s.Status switch
        {
            "Generated" => s.RoadmapText,
            "SkippedNoLegacyFindings" => "_No legacy findings — no modernization roadmap needed._",
            _ => "_Modernization roadmap could not be generated for this report._",
        });
        sb.AppendLine();
    }

    private static void AppendNarrative(StringBuilder sb, NarrativeSection s)
    {
        sb.AppendLine("# Narrative");
        sb.AppendLine();
        sb.AppendLine(s.Status switch
        {
            "Generated" => s.NarrativeText,
            "SkippedNoFindings" => "_No findings — no narrative needed._",
            _ => "_Narrative could not be generated for this report._",
        });
        sb.AppendLine();
    }

    private static void AppendEvidenceAppendix(StringBuilder sb, EvidenceAppendixSection s)
    {
        sb.AppendLine("# Appendix: Evidence");
        sb.AppendLine();
        sb.AppendLine("| Rule ID | File | Line | Evidence Type | Analyzer |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var row in s.Rows)
        {
            sb.AppendLine($"| {EscapeTableCell(row.RuleId)} | {EscapeTableCell(row.FilePath)} | {row.LineStart}-{row.LineEnd} | " +
                $"{EscapeTableCell(row.EvidenceType)} | {EscapeTableCell(row.AnalyzerName)} |");
        }
    }

    /// <summary>
    /// QODR-0058'de keşfedilen bir kaçınılmayan durum: bir tablo hücresi
    /// değerinde kaçırılmamış bir "|" karakteri (ör. `FilePath` içinde),
    /// Markdown tablosuna ekstra bir sütun ekleyip tabloyu bozar. Satır
    /// sonu karakterleri de aynı nedenle (bir tablo satırı tek satır
    /// olmalıdır) boşlukla değiştirilir.
    /// </summary>
    private static string EscapeTableCell(string value) =>
        value.Replace("|", "\\|").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ");
}
