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

/// <summary>
/// `AcceptedRisk`/`Suppressed` hedefleri için `Reason` ve `ExpiresAt`
/// zorunludur (bkz. v6.1 bölüm 8.5 geçiş kuralları).
/// </summary>
public record UpdateFindingStatusRequest(string Status, string? Reason, DateTime? ExpiresAt);

/// <summary>
/// `Reports/ReportContentModel.RiskHeatmapCell` ile aynı şekil, ayrı bir
/// DTO olarak tekrar tanımlanır — `Reports` ve `Findings` modülleri
/// kasıtlı olarak birbirine bağımlı değil (bkz. QODR-0081).
/// </summary>
public record FindingsHeatmapCell(string Category, string Severity, int Count);
