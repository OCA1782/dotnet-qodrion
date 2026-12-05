using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Qodrion.Worker.Tests.Corpus;

public record TruePositiveLabel(string Rule, string File, int Count, string Severity);

public record KnownFalsePositiveLabel(string Rule, string File, int Count, string Reason);

/// <param name="Rule">Mevcut bir kuralla eşlenebiliyorsa kural kimliği; kuralı olmayan sorunlar için null.</param>
/// <param name="Network">Yalnızca ağ gerektiren (OSV) — çevrimdışı ölçüme girmez.</param>
public record MissedLabel(string? Rule, string? File, int Count, string Category, string Description, bool Network);

public record ProjectLabels(
    IReadOnlyList<TruePositiveLabel> TruePositives,
    IReadOnlyList<KnownFalsePositiveLabel> KnownFalsePositives,
    IReadOnlyList<MissedLabel> Missed);

public record LabelSet(int Version, string ReferenceDate, string Method, IReadOnlyDictionary<string, ProjectLabels> Projects);

public record Prediction(string Rule, string File, string Severity);

public record Thresholds(
    double MinPrecision,
    double MinCriticalHighPrecision,
    double MinRecallMappable,
    double MinRecallAll,
    double MinPerProjectMappableRecall,
    int MaxTotalScanMilliseconds,
    int MaxProjectScanMilliseconds);

public record RuleStats(string Rule, int Tp, int Fp, int Fn);

public record ProjectMetrics(string Project, int Tp, int Fp, int FnMapped, int FnUnmapped, int FnNetwork, int CriticalHighTp, int CriticalHighFp, long ElapsedMs)
{
    public double Precision => Tp + Fp == 0 ? 1.0 : (double)Tp / (Tp + Fp);
    public double RecallMappable => Tp + FnMapped == 0 ? 1.0 : (double)Tp / (Tp + FnMapped);
    public double RecallAll => Tp + FnMapped + FnUnmapped == 0 ? 1.0 : (double)Tp / (Tp + FnMapped + FnUnmapped);
}

public record CorpusResult(IReadOnlyList<ProjectMetrics> Projects, IReadOnlyList<RuleStats> Rules)
{
    public int Tp => Projects.Sum(p => p.Tp);
    public int Fp => Projects.Sum(p => p.Fp);
    public int FnMapped => Projects.Sum(p => p.FnMapped);
    public int FnUnmapped => Projects.Sum(p => p.FnUnmapped);
    public int FnNetwork => Projects.Sum(p => p.FnNetwork);
    public int CriticalHighTp => Projects.Sum(p => p.CriticalHighTp);
    public int CriticalHighFp => Projects.Sum(p => p.CriticalHighFp);
    public long TotalElapsedMs => Projects.Sum(p => p.ElapsedMs);

    public double Precision => Tp + Fp == 0 ? 1.0 : (double)Tp / (Tp + Fp);
    public double CriticalHighPrecision => CriticalHighTp + CriticalHighFp == 0 ? 1.0 : (double)CriticalHighTp / (CriticalHighTp + CriticalHighFp);
    public double RecallMappable => Tp + FnMapped == 0 ? 1.0 : (double)Tp / (Tp + FnMapped);
    public double RecallAll => Tp + FnMapped + FnUnmapped == 0 ? 1.0 : (double)Tp / (Tp + FnMapped + FnUnmapped);
}

/// <summary>
/// QODR-0176 — GERÇEK precision/recall hesabı. Doğruluk kümesi (ground truth) = elle triyajlı doğru bulgular ∪ kasıtlı gömülü ama kaçırılan sorunlar
/// (bkz. labels.json "method"); analizör çıktısı bunun TEK kaynağı değildir (eski golden testteki totoloji: beklenti = çıktının kendisi). Eşleşme:
/// (kural, göreli dosya) çoklu kümesi. TP = min(tahmin, doğruluk); FP = tahmin − TP; FN = doğruluk − TP.
/// Etiketlenmemiş her bulgu yanlış pozitiftir (katı) — analizör yeni, doğru bir bulgu üretirse etiketlere eklenmelidir.
/// </summary>
public static class CorpusMetrics
{
    public static CorpusResult Compute(
        LabelSet labels, IReadOnlyDictionary<string, IReadOnlyList<Prediction>> predictions, IReadOnlyDictionary<string, long>? elapsedMs = null)
    {
        var projects = new List<ProjectMetrics>();
        var ruleTp = new Dictionary<string, int>();
        var ruleFp = new Dictionary<string, int>();
        var ruleFn = new Dictionary<string, int>();

        foreach (var (name, label) in labels.Projects.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var truth = new Dictionary<(string Rule, string File), int>();
            foreach (var tp in label.TruePositives)
            {
                truth[(tp.Rule, tp.File)] = truth.GetValueOrDefault((tp.Rule, tp.File)) + tp.Count;
            }

            int fnUnmapped = 0, fnNetwork = 0;
            foreach (var missed in label.Missed)
            {
                if (missed.Network)
                {
                    fnNetwork += missed.Count;
                }
                else if (missed.Rule is not null && missed.File is not null)
                {
                    truth[(missed.Rule, missed.File)] = truth.GetValueOrDefault((missed.Rule, missed.File)) + missed.Count;
                }
                else
                {
                    fnUnmapped += missed.Count;
                }
            }

            var predicted = predictions.TryGetValue(name, out var list) ? list : [];
            var byKey = predicted.GroupBy(p => (p.Rule, p.File)).ToDictionary(g => g.Key, g => g.ToList());

            int tpSum = 0, fpSum = 0, fnSum = 0, chTp = 0, chFp = 0;
            foreach (var key in truth.Keys.Union(byKey.Keys))
            {
                var predictedForKey = byKey.GetValueOrDefault(key) ?? [];
                var truthCount = truth.GetValueOrDefault(key);
                var matched = Math.Min(predictedForKey.Count, truthCount);
                tpSum += matched;
                fpSum += predictedForKey.Count - matched;
                fnSum += truthCount - matched;

                for (var i = 0; i < predictedForKey.Count; i++)
                {
                    if (predictedForKey[i].Severity is "Critical" or "High")
                    {
                        if (i < matched) chTp++; else chFp++;
                    }
                }

                ruleTp[key.Rule] = ruleTp.GetValueOrDefault(key.Rule) + matched;
                ruleFp[key.Rule] = ruleFp.GetValueOrDefault(key.Rule) + predictedForKey.Count - matched;
                ruleFn[key.Rule] = ruleFn.GetValueOrDefault(key.Rule) + truthCount - matched;
            }

            projects.Add(new ProjectMetrics(name, tpSum, fpSum, fnSum, fnUnmapped, fnNetwork, chTp, chFp, elapsedMs?.GetValueOrDefault(name) ?? 0));
        }

        var rules = ruleTp.Keys.Union(ruleFp.Keys).Union(ruleFn.Keys).Order(StringComparer.Ordinal)
            .Select(r => new RuleStats(r, ruleTp.GetValueOrDefault(r), ruleFp.GetValueOrDefault(r), ruleFn.GetValueOrDefault(r)))
            .ToList();
        return new CorpusResult(projects, rules);
    }

    /// <summary>Eşik ihlallerinin okunur listesi (boş = geçti).</summary>
    public static IReadOnlyList<string> CheckThresholds(CorpusResult result, Thresholds t)
    {
        var violations = new List<string>();
        void Min(string name, double actual, double minimum)
        {
            if (actual < minimum)
            {
                violations.Add($"{name} {actual:P1} < eşik {minimum:P1}");
            }
        }

        Min("Precision", result.Precision, t.MinPrecision);
        Min("Critical/High precision", result.CriticalHighPrecision, t.MinCriticalHighPrecision);
        Min("Recall (eşlenebilir)", result.RecallMappable, t.MinRecallMappable);
        Min("Recall (tümü)", result.RecallAll, t.MinRecallAll);
        foreach (var p in result.Projects.Where(p => p.RecallMappable < t.MinPerProjectMappableRecall))
        {
            violations.Add($"{p.Project}: eşlenebilir recall {p.RecallMappable:P1} < proje eşiği {t.MinPerProjectMappableRecall:P1}");
        }

        if (result.TotalElapsedMs > t.MaxTotalScanMilliseconds)
        {
            violations.Add($"Toplam tarama süresi {result.TotalElapsedMs} ms > bütçe {t.MaxTotalScanMilliseconds} ms");
        }

        foreach (var p in result.Projects.Where(p => p.ElapsedMs > t.MaxProjectScanMilliseconds))
        {
            violations.Add($"{p.Project}: {p.ElapsedMs} ms > proje bütçesi {t.MaxProjectScanMilliseconds} ms");
        }

        return violations;
    }

    public static string Report(CorpusResult r, Thresholds t, IReadOnlyList<string> violations)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Korpus precision/recall raporu (QODR-0176)");
        sb.AppendLine();
        sb.AppendLine($"**Durum:** {(violations.Count == 0 ? "GEÇTİ" : "KALDI")} · {r.Projects.Count} proje · TP {r.Tp} · FP {r.Fp} · FN eşlenebilir {r.FnMapped} · FN kuralsız {r.FnUnmapped} · FN ağ {r.FnNetwork}");
        sb.AppendLine();
        sb.AppendLine("| Ölçü | Değer | Eşik |");
        sb.AppendLine("|---|---:|---:|");
        sb.AppendLine($"| Precision | {r.Precision:P1} | ≥ {t.MinPrecision:P1} |");
        sb.AppendLine($"| Critical/High precision | {r.CriticalHighPrecision:P1} | ≥ {t.MinCriticalHighPrecision:P1} |");
        sb.AppendLine($"| Recall (eşlenebilir) | {r.RecallMappable:P1} | ≥ {t.MinRecallMappable:P1} |");
        sb.AppendLine($"| Recall (tümü, kuralsız dahil) | {r.RecallAll:P1} | ≥ {t.MinRecallAll:P1} |");
        sb.AppendLine($"| Toplam tarama süresi | {r.TotalElapsedMs} ms | ≤ {t.MaxTotalScanMilliseconds} ms |");
        sb.AppendLine();
        if (violations.Count > 0)
        {
            sb.AppendLine("## İhlaller");
            foreach (var v in violations)
            {
                sb.AppendLine($"- {v}");
            }

            sb.AppendLine();
        }

        sb.AppendLine("## Proje bazında");
        sb.AppendLine("| Proje | TP | FP | FN (eşl.) | FN (kuralsız) | Precision | Recall (eşl.) | ms |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var p in r.Projects)
        {
            sb.AppendLine($"| {p.Project} | {p.Tp} | {p.Fp} | {p.FnMapped} | {p.FnUnmapped} | {p.Precision:P0} | {p.RecallMappable:P0} | {p.ElapsedMs} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Kural bazında");
        sb.AppendLine("| Kural | TP | FP | FN |");
        sb.AppendLine("|---|---:|---:|---:|");
        foreach (var rule in r.Rules)
        {
            sb.AppendLine($"| {rule.Rule} | {rule.Tp} | {rule.Fp} | {rule.Fn} |");
        }

        return sb.ToString();
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter() },
    };
}
