using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Remediation;

/// <summary>
/// QODR-0116 — `RequiredApprovalCount` opsiyoneldir (1-10, null/verilmezse 1
/// — geriye dönük uyumlu tek-onaylı davranış).
/// </summary>
public record CreateRemediationPlanRequest(List<Guid> FindingIds, [property: StringLength(100)] string? Strategy, int? RequiredApprovalCount = null);

/// <summary>`Reason` zorunludur — reddin gerekçesi audit'e yazılır.</summary>
public record RejectRemediationPlanRequest([property: StringLength(2000)] string Reason);

public record RemediationPlanResponse(
    Guid Id,
    List<Guid> FindingIds,
    string Strategy,
    string Status,
    string? RejectionReason,
    Guid? ApprovedByUserId,
    DateTime? ApprovedAtUtc,
    DateTime CreatedAtUtc,
    int ApprovedCount,
    int RequiredApprovalCount,
    Guid? AppliedByUserId = null,
    DateTime? AppliedAtUtc = null,
    string? AppliedCommitRef = null,
    string? AppliedBranch = null,
    string? AppliedNote = null);

/// <summary>Geliştiricinin değişikliği kendi deposuna uyguladığının bildirimi; `CommitRef` zorunludur.</summary>
public record MarkRemediationAppliedRequest(
    [property: StringLength(200)] string CommitRef,
    [property: StringLength(200)] string? Branch,
    [property: StringLength(1000)] string? Note);

/// <summary>
/// `Path`, gerçek proje kök dizinidir — yalnızca istekte taşınır, DB'ye
/// yazılmaz (QODR-0007 ilkesi).
/// </summary>
public record TriggerDryRunRequest([property: StringLength(1000)] string Path);

public record PatchRunResponse(
    Guid Id,
    Guid RemediationPlanId,
    string Status,
    string? DiffText,
    string? ValidationDiagnostics,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    string? BuildOutcome = null,
    string? BranchSuggestion = null);
