using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;

namespace Qodrion.Api.Reports;

/// <summary>
/// Bir `ScanRun`a ait `Project`/`Finding`/`RiskScore` verisini
/// renderer'lardan (Markdown/DOCX/PDF) bağımsız, format-nötr bir
/// <see cref="ReportContentModel"/>'e dönüştürür.
/// </summary>
public static class ReportContentBuilder
{
    private const int TopCriticalFindingsLimit = 10;

    public static async Task<ReportContentModel> BuildAsync(
        QodrionDbContext db, Guid scanRunId, CancellationToken cancellationToken = default)
    {
        var scanRun = await db.ScanRuns
            .Include(s => s.Project)
            .Include(s => s.Findings)
            .Include(s => s.RiskScore)
            .FirstOrDefaultAsync(s => s.Id == scanRunId, cancellationToken)
            ?? throw new InvalidOperationException($"ScanRun bulunamadı: {scanRunId}");

        var findings = scanRun.Findings.ToList();
        var riskScore = scanRun.RiskScore;
        var factors = riskScore?.FactorsJson is not null
            ? JsonSerializer.Deserialize<RiskFactorBreakdown>(riskScore.FactorsJson)
            : null;

        var executiveSummary = new ExecutiveSummarySection(
            scanRun.Project?.Name ?? "Unknown",
            scanRun.Id,
            scanRun.FinishedAtUtc,
            riskScore?.OverallScore ?? 0,
            riskScore?.GateResult.ToString() ?? "Pending",
            findings.Count,
            findings.Count(f => f.Severity == FindingSeverity.Critical));

        var technicalHealth = new TechnicalHealthSection(
            riskScore?.OverallScore ?? 0,
            factors?.SeverityFactor ?? 0,
            factors?.BusinessCriticalityFactor ?? 0,
            factors?.BlastRadiusFactor ?? 0,
            factors?.TestCoverageRiskFactor ?? 0,
            factors?.ConfidenceFactor ?? 0,
            factors?.LegacyObsolescenceIndex ?? 0,
            LegacyObsolescenceIndexCalculator.Categorize(factors?.LegacyObsolescenceIndex ?? 0));

        var criticalFindings = new CriticalFindingsSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Critical or FindingSeverity.High)
                .OrderByDescending(f => f.Severity)
                .ThenByDescending(f => f.Confidence)
                .Take(TopCriticalFindingsLimit)
                .Select(ToSummary)
                .ToList());

        var quickWins = new QuickWinsSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Low or FindingSeverity.Medium
                    && f.Confidence == FindingConfidence.High)
                .Select(ToSummary)
                .ToList());

        var riskHeatmap = new RiskHeatmapSection(
            findings
                .GroupBy(f => (f.Category, f.Severity))
                .Select(g => new RiskHeatmapCell(g.Key.Category.ToString(), g.Key.Severity.ToString(), g.Count()))
                .OrderBy(c => c.Category)
                .ThenBy(c => c.Severity)
                .ToList());

        var technicalDebt = new TechnicalDebtSection(
            findings.Where(f => f.Category == FindingCategory.Legacy).Select(ToSummary).ToList());

        var remediationPlan = new RemediationPlanSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Critical or FindingSeverity.High
                    && !string.IsNullOrWhiteSpace(f.RemediationHint))
                .Select(f => new RemediationItem(f.RuleId, f.Title, f.Severity.ToString(), f.RemediationHint!))
                .ToList());

        var evidenceAppendix = new EvidenceAppendixSection(
            findings
                .Select(f => new EvidenceRow(
                    f.RuleId, f.FilePath, f.LineStart, f.LineEnd, f.EvidenceType, f.EvidenceHash, f.AnalyzerName))
                .ToList());

        return new ReportContentModel(
            executiveSummary, technicalHealth, criticalFindings, quickWins,
            riskHeatmap, technicalDebt, remediationPlan, evidenceAppendix);
    }

    private static FindingSummary ToSummary(Finding f) => new(
        f.RuleId, f.Title, f.Category.ToString(), f.Severity.ToString(), f.Confidence.ToString(),
        f.FilePath, f.LineStart, f.RemediationHint);
}
