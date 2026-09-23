namespace Qodrion.Api.Messaging;

/// <summary>
/// Bilerek Qodrion.Worker'daki eşdeğeriyle ayrı tutulan mesaj sözleşmesi
/// (bkz. Qodrion.Api/Messaging/ProjectFingerprintMessages.cs için aynı
/// desen). Category/Severity/Confidence/Status alanları string olarak
/// taşınır; Api tarafı kendi Data.Entities enum'larına parse eder.
/// </summary>
/// <summary>
/// QODR-0115 — `EnabledAnalyzers` null/boşsa tüm analyzer'lar çalışır
/// (geriye dönük uyumlu); `TimeoutSeconds` null ise sınırsız.
/// </summary>
public record ScanRequested(
    Guid ScanRunId, Guid ProjectId, string Path, string[] IgnoreRules,
    IReadOnlyList<string>? EnabledAnalyzers = null, int? TimeoutSeconds = null);

public record ScanFindingMessage(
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
    string? RemediationHint);

public record ScanCompleted(
    Guid ScanRunId,
    Guid ProjectId,
    string Status,
    string? Reason,
    string? TechStackJson,
    IReadOnlyList<ScanFindingMessage> Findings);
