namespace Qodrion.Api.Risk;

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
    DateTime CreatedAtUtc);

public record GateThresholdResponse(int WarnThreshold, int BlockThreshold, DateTime? UpdatedAtUtc, Guid? UpdatedByUserId);

public record UpdateGateThresholdRequest(int WarnThreshold, int BlockThreshold);
