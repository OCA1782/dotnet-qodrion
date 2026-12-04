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
/// QODR-0117 — `PreviousFileHashes` verilirse (dosya yolu → SHA256 içerik
/// hash'i), file-local analyzer'lar yalnızca değişen/yeni dosyaları
/// yeniden işler; null ise (varsayılan) tam tarama.
/// </summary>
/// <summary>
/// QODR-0151 — `GitUrl` verilmişse (Path boş geçilir), Worker bu URL'yi
/// doğrudan `git clone` için kullanır; URL ZATEN kimlik doğrulanmıştır
/// (token gömülü) — Api, Worker'ın DB erişimi olmadığı için (QODR-0008)
/// credential çözümlemesini kendi tarafında yapıp sonucu buraya gömer.
/// `GitRef` null ise repo'nun varsayılan branch'i kullanılır.
/// </summary>
public record ScanRequested(
    Guid ScanRunId, Guid ProjectId, string Path, string[] IgnoreRules,
    IReadOnlyList<string>? EnabledAnalyzers = null, int? TimeoutSeconds = null,
    IReadOnlyDictionary<string, string>? PreviousFileHashes = null,
    string? GitUrl = null, string? GitRef = null,
    string? ScanMode = null, bool BuildTestEnabled = false);

/// <summary>
/// QODR-0171 — `RedactedSnippet`: Worker'ın AST dilimi (QODR-0170): bulgunun üyesi, satır numaralı, `SecretRedactor`'dan geçmiş
/// KISA bağlam (API en çok `FindingEvidence.MaxRedactedSnippetLength` karaktere kırpar); sır bulgularında null.
/// </summary>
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
    string? RemediationHint,
    string? RedactedSnippet = null);

/// <summary>
/// QODR-0117 — `FileHashesJson` (dosya yolu → SHA256 içerik hash'i,
/// JSON-serialized) HER scan'de doldurulur (bir sonraki scan'in
/// incremental isteyebilmesi için referans noktası); `SkippedFiles`,
/// bu scan'de değişmemiş olduğu için file-local analyzer'ların yeniden
/// işlemediği dosyaları listeler (`ScanResultConsumer`'ın carry-forward
/// mantığı için) — incremental istenmemişse veya önceki referans yoksa
/// boş/null kalır.
/// QODR-0171 — `CommitSha`/`Branch`: taranan kaynağın Git kimliği (RepositorySnapshot); Git yoksa null.
/// </summary>
public record ScanCompleted(
    Guid ScanRunId,
    Guid ProjectId,
    string Status,
    string? Reason,
    string? TechStackJson,
    IReadOnlyList<ScanFindingMessage> Findings,
    string? FileHashesJson = null,
    IReadOnlyList<string>? SkippedFiles = null,
    string? CommitSha = null,
    string? Branch = null,
    ScanSignals? Signals = null);

/// <summary>QODR-0173 — risk/gate girdisi sinyaller: gerçek bağımlılık grafı (Blast Radius) ve build/test sonucu (Build/Test gate, Test Coverage Risk).</summary>
public record ScanSignals(
    IReadOnlyList<ProjectImpactMessage>? ProjectImpacts = null,
    BuildTestMessage? BuildTest = null);

/// <summary>`ProjectDir`: proje klasörünün mutlak yolu (bulguların FilePath'i ile aynı biçim); `Dependents`: onu kullanan (test olmayan) proje sayısı.</summary>
public record ProjectImpactMessage(string ProjectDir, string ProjectName, int Dependents, int TotalProjects);

/// <summary>`Outcome`: NotRun | Passed | BuildFailed | TestsFailed | TimedOut. `LineCoveragePercent` yalnızca kapsam raporu üretildiyse dolu.</summary>
public record BuildTestMessage(
    string Outcome,
    int BuildErrors,
    int BuildWarnings,
    int? TestsTotal,
    int? TestsPassed,
    int? TestsFailed,
    int? TestsSkipped,
    double? LineCoveragePercent,
    string? Reason,
    string? OutputTail);

