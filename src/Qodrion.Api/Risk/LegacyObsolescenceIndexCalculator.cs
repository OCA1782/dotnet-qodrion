using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Risk;

/// <summary>
/// v6.1 bölüm 8.3 — Legacy Obsolescence Index: 5 faktörlü ağırlıklı skor
/// (0-100), yalnızca `QD-LEGACY-*` bulgularına dayanır.
/// - Framework EOL Durumu %30: `QD-LEGACY-EOL-001` (desteği bitmiş) → 100,
///   yoksa `QD-LEGACY-EOL-002` (12 ay içinde bitecek) → 50, yoksa 0.
/// - Bağımlılık Kilitlenmesi %20: `QD-LEGACY-DEP-001` (packages.config)
///   varlığı, ikili (100/0).
/// - WCF/WebForms Yoğunluğu %20: `QD-LEGACY-PATTERN-001/002` bulgu SAYISI
///   (her bulgu +25, 100'de clamp'lenir).
/// - Build Ortamı Bağımlılığı %15: bu sprintte gerçek Windows Agent build
///   tespiti yok (Faz 2); MVP'de sabit/nötr bir varsayılan (50) kullanılır.
/// - Migration Blocker Sayısı %15: yalnızca `QD-LEGACY-PATTERN-002`
///   (WebForms — RuleCatalog'da migration blocker olarak işaretli) bulgu
///   sayısı (her bulgu +50, 100'de clamp'lenir).
/// </summary>
public static class LegacyObsolescenceIndexCalculator
{
    private const int BuildEnvironmentDefaultFactor = 50;

    public static int Calculate(IReadOnlyList<Finding> findings)
    {
        var eolFactor = findings.Any(f => f.RuleId == "QD-LEGACY-EOL-001")
            ? 100
            : findings.Any(f => f.RuleId == "QD-LEGACY-EOL-002") ? 50 : 0;

        var dependencyLockFactor = findings.Any(f => f.RuleId == "QD-LEGACY-DEP-001") ? 100 : 0;

        var wcfWebFormsCount = findings.Count(f => f.RuleId is "QD-LEGACY-PATTERN-001" or "QD-LEGACY-PATTERN-002");
        var wcfWebFormsFactor = Math.Min(100, wcfWebFormsCount * 25);

        var migrationBlockerCount = findings.Count(f => f.RuleId == "QD-LEGACY-PATTERN-002");
        var migrationBlockerFactor = Math.Min(100, migrationBlockerCount * 50);

        var overall =
            0.30 * eolFactor +
            0.20 * dependencyLockFactor +
            0.20 * wcfWebFormsFactor +
            0.15 * BuildEnvironmentDefaultFactor +
            0.15 * migrationBlockerFactor;

        return Math.Clamp((int)Math.Round(overall), 0, 100);
    }

    /// <summary>v6.1 bölüm 8.3 tablosu: 0-24 Düşük, 25-49 Orta, 50-74 Yüksek, 75-100 Kritik.</summary>
    public static string Categorize(int index) => index switch
    {
        >= 75 => "Kritik",
        >= 50 => "Yüksek",
        >= 25 => "Orta",
        _ => "Düşük",
    };
}
