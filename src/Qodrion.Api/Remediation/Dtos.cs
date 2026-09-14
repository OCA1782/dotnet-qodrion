namespace Qodrion.Api.Remediation;

public record CreateRemediationPlanRequest(List<Guid> FindingIds, string? Strategy);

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
    DateTime CreatedAtUtc);
