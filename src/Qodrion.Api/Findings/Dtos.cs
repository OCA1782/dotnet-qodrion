namespace Qodrion.Api.Findings;

public record FindingResponse(
    Guid Id,
    Guid ScanRunId,
    string RuleId,
    string Title,
    string Category,
    string Severity,
    string Confidence,
    string FilePath,
    int? LineStart,
    int? LineEnd,
    string EvidenceType,
    string? EvidenceHash,
    string AnalyzerName,
    string AnalyzerVersion,
    string? RemediationHint,
    string LifecycleStatus,
    DateTime CreatedAtUtc);
