using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Ai;

/// <summary>
/// v6.1 bölüm 1.1.1 "Context Builder" — bir `Finding`'den, AI'a
/// gönderilecek minimum ve redakte edilmiş bağlamı üretir.
/// </summary>
public static class AiContextBuilder
{
    public static async Task<AiContextResult> BuildAsync(
        QodrionDbContext db, Guid findingId, CancellationToken cancellationToken = default)
    {
        var finding = await db.Findings
            .Include(f => f.ScanRun)
            .ThenInclude(s => s!.RiskScore)
            .FirstOrDefaultAsync(f => f.Id == findingId, cancellationToken)
            ?? throw new InvalidOperationException($"Finding bulunamadı: {findingId}");

        var titleRedaction = RedactionMiddleware.Redact(finding.Title);
        var hintRedaction = finding.RemediationHint is not null
            ? RedactionMiddleware.Redact(finding.RemediationHint)
            : null;

        var riskScore = finding.ScanRun?.RiskScore;

        var context = new AiContext(
            finding.Id,
            finding.RuleId,
            finding.Category.ToString(),
            finding.Severity.ToString(),
            finding.Confidence.ToString(),
            finding.FilePath,
            titleRedaction.Text,
            hintRedaction?.Text,
            riskScore?.OverallScore,
            riskScore?.GateResult.ToString(),
            finding.LifecycleStatus.ToString());

        var redactionApplied = titleRedaction.RedactionApplied || (hintRedaction?.RedactionApplied ?? false);

        return new AiContextResult(context, redactionApplied);
    }
}
