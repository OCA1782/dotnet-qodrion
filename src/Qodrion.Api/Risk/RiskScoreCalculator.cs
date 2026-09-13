using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Risk;

public record RiskFactorBreakdown(
    int SeverityFactor,
    int BusinessCriticalityFactor,
    int BlastRadiusFactor,
    int TestCoverageRiskFactor,
    int ConfidenceFactor,
    int LegacyObsolescenceIndex = 0);

public record RiskScoreResult(int OverallScore, RiskFactorBreakdown Factors);

/// <summary>
/// v6.1 bölüm 8.1 — Faz 1 statik risk modeli (5 faktör, ağırlıklı):
/// Severity %40 (en yüksek severity'li bulgu esas alınır — tek bir
/// Critical bulgu, çok sayıda Low bulgu arasında sulandırılmaz),
/// Business Criticality %20 (Project.Criticality), Blast Radius %20
/// (MVP yaklaşıklığı: aynı dosyada en çok bulgu biriken dosyanın bulgu
/// sayısı — gerçek "etkilenen modül sayısı" analizi Faz 2 kapsamındadır),
/// Test Coverage Risk %10 (QD-DOTNET-TEST-* bulgu varlığı, ikili),
/// Confidence %10 (ortalama). Faz 2'nin 8 faktörlü modeli (Exploitability,
/// Change Frequency, Runtime Signal) bu sprintte kapsam dışıdır — bu
/// sinyaller için henüz bir veri kaynağı yok.
/// </summary>
public static class RiskScoreCalculator
{
    public static RiskScoreResult Calculate(IReadOnlyList<Finding> findings, ProjectCriticality criticality)
    {
        var criticalityFactor = CriticalityWeight(criticality);

        if (findings.Count == 0)
        {
            return new RiskScoreResult(0, new RiskFactorBreakdown(0, criticalityFactor, 0, 0, 0));
        }

        var severityFactor = findings.Max(f => SeverityWeight(f.Severity));
        var maxFindingsPerFile = findings.GroupBy(f => f.FilePath).Max(g => g.Count());
        var blastRadiusFactor = Math.Min(100, maxFindingsPerFile * 20);
        var testCoverageFactor = findings.Any(f => f.RuleId.StartsWith("QD-DOTNET-TEST-", StringComparison.OrdinalIgnoreCase)) ? 100 : 0;
        var confidenceFactor = (int)Math.Round(findings.Average(f => ConfidenceWeight(f.Confidence)));

        var overall = (int)Math.Round(
            0.40 * severityFactor +
            0.20 * criticalityFactor +
            0.20 * blastRadiusFactor +
            0.10 * testCoverageFactor +
            0.10 * confidenceFactor);

        return new RiskScoreResult(
            Math.Clamp(overall, 0, 100),
            new RiskFactorBreakdown(severityFactor, criticalityFactor, blastRadiusFactor, testCoverageFactor, confidenceFactor));
    }

    private static int SeverityWeight(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Critical => 100,
        FindingSeverity.High => 70,
        FindingSeverity.Medium => 40,
        FindingSeverity.Low => 10,
        _ => 0,
    };

    private static int ConfidenceWeight(FindingConfidence confidence) => confidence switch
    {
        FindingConfidence.High => 100,
        FindingConfidence.Medium => 60,
        FindingConfidence.Low => 20,
        _ => 0,
    };

    private static int CriticalityWeight(ProjectCriticality criticality) => criticality switch
    {
        ProjectCriticality.Critical => 100,
        ProjectCriticality.High => 75,
        ProjectCriticality.Normal => 50,
        ProjectCriticality.Low => 25,
        _ => 0,
    };
}
