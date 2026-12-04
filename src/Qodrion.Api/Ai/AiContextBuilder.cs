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

        // QODR-0170 — Worker'ın AST dilimi (FindingEvidence.RedactedSnippet): AI artık yalnızca metadata değil, bulgunun üyesinin kısa,
        // satır numaralı dilimini görür. Savunma derinliği: Api'de bir kez daha redakte edilir.
        var snippet = await db.FindingEvidences
            .Where(e => e.FindingId == findingId && e.RedactedSnippet != null)
            .OrderBy(e => e.CreatedAtUtc)
            .Select(e => e.RedactedSnippet)
            .FirstOrDefaultAsync(cancellationToken);
        var snippetRedaction = snippet is not null ? RedactionMiddleware.Redact(snippet) : null;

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
            finding.LifecycleStatus.ToString(),
            finding.LineStart,
            finding.LineEnd,
            snippetRedaction?.Text);

        var redactionApplied = titleRedaction.RedactionApplied || (hintRedaction?.RedactionApplied ?? false)
            || (snippetRedaction?.RedactionApplied ?? false);

        return new AiContextResult(context, redactionApplied);
    }
}
