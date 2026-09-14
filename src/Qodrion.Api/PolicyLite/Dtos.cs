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
