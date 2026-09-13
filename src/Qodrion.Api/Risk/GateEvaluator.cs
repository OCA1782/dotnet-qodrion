using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Risk;

/// <summary>
/// v6.1 bölüm 8.4 — Gate Kararları: Pass (&lt;40), Warn (40-69),
/// Block (&gt;=70). Herhangi bir Critical + Security kategorisi finding
/// varsa, toplam skordan bağımsız olarak otomatik Block uygulanır.
/// </summary>
public static class GateEvaluator
{
    public static GateResult Evaluate(int overallScore, IReadOnlyList<Finding> findings)
    {
        var hasCriticalSecurityFinding = findings.Any(f =>
            f.Severity == FindingSeverity.Critical && f.Category == FindingCategory.Security);

        if (hasCriticalSecurityFinding)
        {
            return GateResult.Block;
        }

        return overallScore switch
        {
            >= 70 => GateResult.Block,
            >= 40 => GateResult.Warn,
            _ => GateResult.Pass,
        };
    }
}
