using System.ComponentModel.DataAnnotations;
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
    DateTime CreatedAtUtc,
    Guid? AssignedToUserId,
    IReadOnlyList<FindingEvidenceResponse>? Evidence = null);

/// <summary>QODR-0171 — v6.1 FindingEvidence: konum + hash + (varsa) redakte/kırpılmış kısa bağlam; tam kaynak kod YOK.</summary>
public record FindingEvidenceResponse(Guid Id, string EvidenceType, string Location, string? SnippetHash, string? RedactedSnippet);

/// <summary>
/// `AcceptedRisk`/`Suppressed` hedefleri için `Reason` ve `ExpiresAt`
/// zorunludur (bkz. v6.1 bölüm 8.5 geçiş kuralları).
/// </summary>
public record UpdateFindingStatusRequest([property: StringLength(50)] string Status, [property: StringLength(2000)] string? Reason, DateTime? ExpiresAt);

/// <summary>QODR-0106 — `UserId: null` ataması kaldırır.</summary>
public record UpdateFindingAssigneeRequest(Guid? UserId);

/// <summary>
/// `Reports/ReportContentModel.RiskHeatmapCell` ile aynı şekil, ayrı bir
/// DTO olarak tekrar tanımlanır — `Reports` ve `Findings` modülleri
/// kasıtlı olarak birbirine bağımlı değil (bkz. QODR-0081).
/// </summary>
public record FindingsHeatmapCell(string Category, string Severity, int Count);
