using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Risk;

/// <summary>
/// QODR-0122 — `IsGateOverridden` yalnızca AKTİF (süresi dolmamış) bir
/// `GateOverride` varsa true'dur; `GateResult`'ın kendisi HİÇ değişmez
/// (ham hesaplanan değer korunur, override ayrı bir bilgi katmanıdır).
/// </summary>
public record RiskScoreResponse(
    Guid ScanRunId,
    int OverallScore,
    string GateResult,
    int SeverityFactor,
    int BusinessCriticalityFactor,
    int BlastRadiusFactor,
    int TestCoverageRiskFactor,
    int ConfidenceFactor,
    int LegacyObsolescenceIndex,
    string LegacyObsolescenceCategory,
    DateTime CreatedAtUtc,
    bool IsGateOverridden,
    DateTime? GateOverrideExpiresAtUtc,
    string? GateOverrideReason,
    string ScopeType = "Scan",
    string? ThresholdsJson = null,
    IReadOnlyList<GateDecision>? Gates = null,
    IReadOnlyDictionary<string, int>? CategoryScores = null,
    string BlastRadiusSource = RiskSignalSources.FileProxy,
    string TestCoverageRiskSource = RiskSignalSources.RuleProxy);

public record GateThresholdResponse(int WarnThreshold, int BlockThreshold, DateTime? UpdatedAtUtc, Guid? UpdatedByUserId);

public record UpdateGateThresholdRequest(int WarnThreshold, int BlockThreshold);

/// <summary>QODR-0122 — Break-Glass: `Reason` zorunlu; `ValidHours` 1-72 aralığında olmalıdır.</summary>
public record GateOverrideRequest([property: StringLength(2000)] string Reason, int ValidHours);

public record GateOverrideResponse(
    Guid Id, Guid ScanRunId, Guid ApproverUserId, string Reason, DateTime ExpiresAtUtc, DateTime CreatedAtUtc);
