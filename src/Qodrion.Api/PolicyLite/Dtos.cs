namespace Qodrion.Api.PolicyLite;

public record PolicyRuleResponse(
    Guid Id,
    string RuleId,
    string Category,
    string Severity,
    string Title,
    bool IsEnabled,
    string? DisabledReason,
    DateTime? DisabledAtUtc);

public record ActivePolicyResponse(
    Guid PolicyPackId,
    string Name,
    string Version,
    IReadOnlyList<PolicyRuleResponse> Rules);

/// <summary>`Reason`, `IsEnabled=false` (disable) isteklerinde zorunludur.</summary>
public record UpdatePolicyRuleRequest(bool IsEnabled, string? Reason);

/// <summary>QODR-0074 — `GET /api/policies/packs` liste öğesi.</summary>
public record PolicyPackSummaryResponse(Guid Id, string Name, string Version, bool IsActive, DateTime CreatedAtUtc);

/// <summary>
/// QODR-0075 — `Type` "RuleToggle" ise `RuleId`+`IsEnabled` (disable için
/// `Reason` zorunlu) zorunludur; "PackActivation" ise `PolicyPackId` zorunludur.
/// </summary>
public record CreatePolicyChangeRequestRequest(string Type, string? RuleId, bool? IsEnabled, string? Reason, Guid? PolicyPackId);

/// <summary>QODR-0075 — reddetmede gerekçe zorunludur (mevcut rule-disable deseniyle tutarlı).</summary>
public record RejectPolicyChangeRequest(string Reason);

public record PolicyChangeRequestResponse(
    Guid Id,
    string Type,
    string TargetId,
    string Status,
    Guid? ProposedByUserId,
    DateTime CreatedAtUtc,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? RejectionReason);
