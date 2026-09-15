namespace Qodrion.Worker.Messaging;

/// <summary>
/// Qodrion.Api'deki eşdeğeriyle kasıtlı olarak ayrı tutulan mesaj
/// sözleşmesi (bkz. Qodrion.Api/Messaging/RemediationMessages.cs).
/// `TemplateKey`, Api'nin `RemediationRuleCatalog`'undan zaten
/// çözülmüş olarak gelir — Worker, `RuleId`'den şablon eşlemesi
/// yapmaz (tek kaynak Api'dedir).
/// </summary>
public record RemediationFindingInfo(
    Guid FindingId,
    string RuleId,
    string TemplateKey,
    string FilePath,
    int? LineStart,
    int? LineEnd);

public record RemediationDryRunRequested(Guid PatchRunId, string Path, IReadOnlyList<RemediationFindingInfo> Findings);

public record RemediationDryRunCompleted(Guid PatchRunId, string Status, string? DiffText, string? ValidationDiagnostics);
