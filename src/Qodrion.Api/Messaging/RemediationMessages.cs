namespace Qodrion.Api.Messaging;

/// <summary>
/// Bilerek Qodrion.Worker'daki eşdeğeriyle ayrı tutulan mesaj sözleşmesi
/// (bkz. Qodrion.Worker/Messaging/RemediationMessages.cs). `TemplateKey`,
/// `RemediationRuleCatalog`'dan çözülür — Worker kendi başına `RuleId`'den
/// şablon eşlemesi yapmaz (tek kaynak Api'dedir).
/// </summary>
public record RemediationFindingInfo(
    Guid FindingId,
    string RuleId,
    string TemplateKey,
    string FilePath,
    int? LineStart,
    int? LineEnd);

/// <summary>
/// `Path`, gerçek proje kök dizinidir — istekte taşınır, DB'ye yazılmaz
/// (QODR-0007 ilkesi).
/// </summary>
public record RemediationDryRunRequested(Guid PatchRunId, string Path, IReadOnlyList<RemediationFindingInfo> Findings);

public record RemediationDryRunCompleted(Guid PatchRunId, string Status, string? DiffText, string? ValidationDiagnostics);
