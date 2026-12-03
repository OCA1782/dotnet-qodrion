using System.ComponentModel.DataAnnotations;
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
public record UpdatePolicyRuleRequest(bool IsEnabled, [property: StringLength(2000)] string? Reason);

/// <summary>QODR-0074 — `GET /api/policies/packs` liste öğesi.</summary>
public record PolicyPackSummaryResponse(Guid Id, string Name, string Version, bool IsActive, DateTime CreatedAtUtc);

/// <summary>
/// QODR-0075 — `Type` "RuleToggle" ise `RuleId`+`IsEnabled` (disable için
/// `Reason` zorunlu) zorunludur; "PackActivation" ise `PolicyPackId` zorunludur.
/// QODR-0116 — `RequiredApprovalCount` opsiyoneldir (1-10, null/verilmezse 1
/// — geriye dönük uyumlu tek-onaylı davranış).
/// </summary>
public record CreatePolicyChangeRequestRequest(
    string Type, string? RuleId, bool? IsEnabled, [property: StringLength(2000)] string? Reason, Guid? PolicyPackId, int? RequiredApprovalCount = null);

/// <summary>QODR-0075 — reddetmede gerekçe zorunludur (mevcut rule-disable deseniyle tutarlı).</summary>
public record RejectPolicyChangeRequest([property: StringLength(2000)] string Reason);

/// <summary>
/// QODR-0086 — `ProposedIsEnabled`/`RuleTitle` yalnızca `Type ==
/// "RuleToggle"` için dolu; `TargetPackName`/`TargetPackVersion`
/// yalnızca `Type == "PackActivation"` için dolu (önceden hiçbiri
/// açığa çıkmıyordu — Reviewer/Approver yalnızca ham bir `TargetId`
/// görüyordu).
/// </summary>
public record PolicyChangeRequestResponse(
    Guid Id,
    string Type,
    string TargetId,
    string Status,
    Guid? ProposedByUserId,
    DateTime CreatedAtUtc,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? RejectionReason,
    bool? ProposedIsEnabled,
    string? RuleTitle,
    string? TargetPackName,
    string? TargetPackVersion,
    int ApprovedCount,
    int RequiredApprovalCount);

/// <summary>
/// QODR-0086 — bir pack'in kuralları ile tenant'ın aktif pack'inin
/// kuralları arasındaki kural-seviyesi diff. `ChangeType` ∈ `Added`
/// (yalnızca önerilen tarafta var), `Removed` (yalnızca mevcut tarafta
/// var), `Changed` (her ikisinde de var ama severity/enabled farklı),
/// `Unchanged`.
/// </summary>
public record PolicyRuleDiffEntry(
    string RuleId,
    string ChangeType,
    string Title,
    string? CurrentSeverity,
    string? ProposedSeverity,
    bool? CurrentEnabled,
    bool? ProposedEnabled);
