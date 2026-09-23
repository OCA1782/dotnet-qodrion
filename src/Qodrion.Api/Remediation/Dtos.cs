namespace Qodrion.Api.Remediation;

/// <summary>
/// QODR-0116 — `RequiredApprovalCount` opsiyoneldir (1-10, null/verilmezse 1
/// — geriye dönük uyumlu tek-onaylı davranış).
/// </summary>
public record CreateRemediationPlanRequest(List<Guid> FindingIds, string? Strategy, int? RequiredApprovalCount = null);

/// <summary>`Reason` zorunludur — reddin gerekçesi audit'e yazılır.</summary>
public record RejectRemediationPlanRequest(string Reason);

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
    int RequiredApprovalCount);

/// <summary>
/// `Path`, gerçek proje kök dizinidir — yalnızca istekte taşınır, DB'ye
/// yazılmaz (QODR-0007 ilkesi).
/// </summary>
public record TriggerDryRunRequest(string Path);

public record PatchRunResponse(
    Guid Id,
    Guid RemediationPlanId,
    string Status,
    string? DiffText,
    string? ValidationDiagnostics,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);
