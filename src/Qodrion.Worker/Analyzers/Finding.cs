namespace Qodrion.Worker.Analyzers;

/// <summary>
/// v6.1 Canonical Finding Schema (bölüm 11.4 / bölüm 6). Bu sprintte
/// yalnızca in-memory/test amaçlıdır; DB'ye yazımı Sprint 3 (Finding &amp;
/// Risk Engine) kapsamındadır.
/// </summary>
public record Finding(
    string RuleId,
    string Title,
    FindingCategory Category,
    Severity Severity,
    Confidence Confidence,
    string FilePath,
    int? LineStart,
    int? LineEnd,
    string EvidenceType,
    string? EvidenceHash,
    string AnalyzerName,
    string AnalyzerVersion,
    string? RemediationHint)
{
    public Guid FindingId { get; init; } = Guid.NewGuid();
}
