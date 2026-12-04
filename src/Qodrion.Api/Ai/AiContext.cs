namespace Qodrion.Api.Ai;

/// <summary>
/// v6.1 bölüm 1.1.1 "Context Builder" çıktısı — format-nötr, minimum
/// AI bağlamı. Tam dosya içeriği/repository asla taşınmaz (Api'nin
/// zaten böyle bir erişimi yok, bkz. `architecture/ai-saglayici-ve-context-mimarisi.md`).
/// </summary>
public record AiContext(
    Guid FindingId,
    string RuleId,
    string Category,
    string Severity,
    string Confidence,
    string FilePath,
    string RedactedTitle,
    string? RedactedRemediationHint,
    int? OverallRiskScore,
    string? GateResult,
    string LifecycleStatus,
    int? LineStart = null,
    int? LineEnd = null,
    string? RedactedSnippet = null);

/// <summary>`RedactionApplied`, bu context için `PromptRun.RedactionApplied` alanına aktarılır.</summary>
public record AiContextResult(AiContext Context, bool RedactionApplied);
