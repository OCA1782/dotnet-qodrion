using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;

namespace Qodrion.Api.Risk;

public record RiskFactorBreakdown(
    int SeverityFactor,
    int BusinessCriticalityFactor,
    int BlastRadiusFactor,
    int TestCoverageRiskFactor,
    int ConfidenceFactor,
    int LegacyObsolescenceIndex = 0,
    string BlastRadiusSource = RiskSignalSources.FileProxy,
    string TestCoverageSource = RiskSignalSources.RuleProxy);

/// <summary>QODR-0173 — faktörün hangi veriden üretildiği (denetlenebilirlik): gerçek sinyal mi, eski yaklaşıklık mı.</summary>
public static class RiskSignalSources
{
    public const string DependencyGraph = "DependencyGraph";
    public const string FileProxy = "FileProxy";
    public const string Coverage = "Coverage";
    public const string RuleProxy = "RuleProxy";
}

/// <summary>QODR-0173 — Worker'dan gelen gerçek sinyaller. Boş/null ise eski yaklaşıklıklar kullanılır (geriye dönük uyum).</summary>
public record RiskSignals(IReadOnlyList<ProjectImpactMessage>? ProjectImpacts = null, double? LineCoveragePercent = null);

public record RiskScoreResult(int OverallScore, RiskFactorBreakdown Factors, IReadOnlyDictionary<string, int>? CategoryScores = null);

/// <summary>
/// v6.1 bölüm 8.1 — Faz 1 statik risk modeli (5 faktör, ağırlıklı):
/// Severity %40 (en yüksek severity'li bulgu esas alınır — tek bir
/// Critical bulgu, çok sayıda Low bulgu arasında sulandırılmaz),
/// Business Criticality %20 (Project.Criticality), Blast Radius %20
/// (QODR-0173: gerçek proje bağımlılık grafı — bulgunun bulunduğu projeyi
/// doğrudan/dolaylı kullanan modüllerin oranı; graf yoksa eski yaklaşıklık:
/// aynı dosyada en çok bulgu biriken dosyanın bulgu sayısı),
/// Test Coverage Risk %10 (QODR-0173: ölçülen satır kapsamının tümleyeni,
/// 100 − kapsam%; kapsam ölçülmediyse eski yaklaşıklık: QD-DOTNET-TEST-*
/// bulgu varlığı, ikili),
/// Confidence %10 (ortalama). Faz 2'nin 8 faktörlü modeli (Exploitability,
/// Change Frequency, Runtime Signal) bu sprintte kapsam dışıdır — bu
/// sinyaller için henüz bir veri kaynağı yok.
/// </summary>
public static class RiskScoreCalculator
{
    public static RiskScoreResult Calculate(IReadOnlyList<Finding> findings, ProjectCriticality criticality, RiskSignals? signals = null)
    {
        var overall = CalculateScope(findings, criticality, signals);

        // QODR-0173 — kategori bazlı skor: aynı 5 faktörlü model, yalnızca o kategorinin bulgularına uygulanır.
        var categoryScores = Enum.GetValues<FindingCategory>().ToDictionary(
            category => category.ToString(),
            category => CalculateScope(findings.Where(f => f.Category == category).ToList(), criticality, signals).OverallScore);

        return overall with { CategoryScores = categoryScores };
    }

    private static RiskScoreResult CalculateScope(IReadOnlyList<Finding> findings, ProjectCriticality criticality, RiskSignals? signals)
    {
        var criticalityFactor = CriticalityWeight(criticality);

        if (findings.Count == 0)
        {
            return new RiskScoreResult(0, new RiskFactorBreakdown(0, criticalityFactor, 0, 0, 0));
        }

        var severityFactor = findings.Max(f => SeverityWeight(f.Severity));

        var (blastRadiusFactor, blastSource) = BlastRadius(findings, signals);
        var (testCoverageFactor, coverageSource) = TestCoverageRisk(findings, signals);
        var confidenceFactor = (int)Math.Round(findings.Average(f => ConfidenceWeight(f.Confidence)));

        var overall = (int)Math.Round(
            0.40 * severityFactor +
            0.20 * criticalityFactor +
            0.20 * blastRadiusFactor +
            0.10 * testCoverageFactor +
            0.10 * confidenceFactor);

        return new RiskScoreResult(
            Math.Clamp(overall, 0, 100),
            new RiskFactorBreakdown(severityFactor, criticalityFactor, blastRadiusFactor, testCoverageFactor, confidenceFactor,
                BlastRadiusSource: blastSource, TestCoverageSource: coverageSource));
    }

    /// <summary>
    /// Bulgunun sahibi proje = dosya yolunu kapsayan EN DERİN proje klasörü. Faktör = en etkili bulgunun projesine bağımlı modül
    /// oranı (Dependents / (Toplam−1)); hiçbir projede olmayan dosyalar (Dockerfile, CI…) 0 katkı verir. Tek projeli depoda
    /// kimse bağımlı olmadığından 0'dır — "başka modülü kırma" riski gerçekten yoktur.
    /// </summary>
    public static (int Factor, string Source) BlastRadius(IReadOnlyList<Finding> findings, RiskSignals? signals)
    {
        if (signals?.ProjectImpacts is not { Count: > 0 } impacts)
        {
            var maxFindingsPerFile = findings.GroupBy(f => f.FilePath).Max(g => g.Count());
            return (Math.Min(100, maxFindingsPerFile * 20), RiskSignalSources.FileProxy);
        }

        var ordered = impacts
            .Select(i => (Impact: i, Dir: NormalizeDir(i.ProjectDir)))
            .OrderByDescending(x => x.Dir.Length)
            .ToList();

        var factor = 0;
        foreach (var finding in findings)
        {
            var path = finding.FilePath.Replace('\\', '/');
            var owner = ordered.FirstOrDefault(x => path.StartsWith(x.Dir, StringComparison.OrdinalIgnoreCase));
            if (owner.Impact is null)
            {
                continue;
            }

            var denominator = Math.Max(1, owner.Impact.TotalProjects - 1);
            factor = Math.Max(factor, (int)Math.Round(100.0 * Math.Min(owner.Impact.Dependents, denominator) / denominator));
        }

        return (factor, RiskSignalSources.DependencyGraph);
    }

    private static string NormalizeDir(string dir) => dir.Replace('\\', '/').TrimEnd('/') + "/";

    /// <summary>Ölçülmüş kapsam varsa risk = 100 − kapsam%; yoksa eski ikili yaklaşıklık (QD-DOTNET-TEST-* bulgusu varlığı).</summary>
    public static (int Factor, string Source) TestCoverageRisk(IReadOnlyList<Finding> findings, RiskSignals? signals)
    {
        if (signals?.LineCoveragePercent is { } coverage)
        {
            return ((int)Math.Round(Math.Clamp(100 - coverage, 0, 100)), RiskSignalSources.Coverage);
        }

        var hasTestFinding = findings.Any(f => f.RuleId.StartsWith("QD-DOTNET-TEST-", StringComparison.OrdinalIgnoreCase));
        return (hasTestFinding ? 100 : 0, RiskSignalSources.RuleProxy);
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
