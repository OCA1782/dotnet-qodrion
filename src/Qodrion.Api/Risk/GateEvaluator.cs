using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Risk;

/// <summary>
/// v6.1 bölüm 8.4 — Gate Kararları: Pass (&lt;40), Warn (40-69),
/// Block (&gt;=70) varsayılan eşiklerdir; QODR-0082'den itibaren tenant
/// başına (`GateThresholdConfig` ile) yapılandırılabilir. Herhangi bir
/// Critical + Security kategorisi finding varsa, eşiklerden bağımsız
/// olarak otomatik Block uygulanır — bu bir eşik değil, sabit kalan
/// ayrı bir kural.
/// </summary>
public static class GateEvaluator
{
    public const int DefaultWarnThreshold = 40;
    public const int DefaultBlockThreshold = 70;

    /// <summary>QODR-0171 — v6.1 <c>RiskScore.thresholds_json</c>: gate'in hesaplandığı eşikler (denetlenebilirlik).</summary>
    public static string ThresholdsJson(int warnThreshold, int blockThreshold, bool tenantConfigured) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            warn = warnThreshold,
            block = blockThreshold,
            criticalSecurityAutoBlock = true,
            source = tenantConfigured ? "tenant" : "default",
        });

    public static GateResult Evaluate(
        int overallScore,
        IReadOnlyList<Finding> findings,
        int warnThreshold = DefaultWarnThreshold,
        int blockThreshold = DefaultBlockThreshold)
    {
        var hasCriticalSecurityFinding = findings.Any(f =>
            f.Severity == FindingSeverity.Critical && f.Category == FindingCategory.Security);

        if (hasCriticalSecurityFinding)
        {
            return GateResult.Block;
        }

        if (overallScore >= blockThreshold)
        {
            return GateResult.Block;
        }

        if (overallScore >= warnThreshold)
        {
            return GateResult.Warn;
        }

        return GateResult.Pass;
    }
}
