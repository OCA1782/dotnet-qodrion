using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Scans;

/// <summary>
/// Gerçek proje yolu DB'ye hiç yazılmaz (QODR-0007 ilkesi); bu nedenle her
/// scan talebinde tekrar taşınır. MVP'de yalnızca "Full Scan" desteklenir.
/// QODR-0115 — `EnabledAnalyzers` null/boşsa tüm analyzer'lar çalışır
/// (geriye dönük uyumlu, bkz. `KnownAnalyzerNames`); `TimeoutSeconds`
/// verilirse 10-3600 aralığında olmalıdır.
/// QODR-0117 — `IncrementalScan=true` ise, projenin en son
/// `FileHashesJson`'ı dolu scan'i baz alınarak yalnızca değişen dosyalar
/// yeniden analiz edilir; böyle bir referans yoksa (ilk scan) sessizce
/// tam taramaya düşer (fail-open).
/// </summary>
/// <summary>
/// QODR-0151 — `Path` ve `GitUrl` birbirini dışlar: ya bir local klasör
/// yolu (Path), ya da bir uzak repo URL'si (GitUrl, + opsiyonel GitRef/
/// GitCredentialId) verilir. İkisi de verilmezse veya ikisi de verilirse
/// 400 döner (bkz. `ScanEndpoints`).
/// </summary>
public record StartScanRequest(
    [property: StringLength(1000)] string? Path, IReadOnlyList<string>? EnabledAnalyzers = null, int? TimeoutSeconds = null, bool IncrementalScan = false,
    [property: StringLength(2000)] string? GitUrl = null, [property: StringLength(255)] string? GitRef = null, Guid? GitCredentialId = null,
    [property: StringLength(20)] string? ScanMode = null, bool BuildTestEnabled = false);

/// <summary>
/// QODR-0115 — Worker'ın `ScanOrchestrator.DefaultAnalyzers`'ının isimleriyle
/// birebir eşleşmesi gereken, Api tarafında bağımsız tutulan liste (Api,
/// Worker'a ProjectReference vermiyor — mesaj sözleşmeleriyle aynı desen).
/// </summary>
public static class KnownAnalyzerNames
{
    public static readonly IReadOnlyList<string> All =
    [
        "GitleaksSecretScanner",
        "ConfigSecurityAnalyzer",
        "NuGetDependencyAnalyzer",
        "LegacyDotNetAnalyzer",
        "RoslynArchitectureAnalyzer",
        "SecurityAnalyzer",
        "DockerfileAnalyzer",
        "TestDiscoveryAnalyzer",
        "MaintainabilityAnalyzer",
        "CiCdAnalyzer",
    ];
}

public record ScanRunResponse(
    Guid Id,
    Guid ProjectId,
    string Status,
    string Profile,
    string ScanMode,
    bool BuildTestEnabled,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    string? ScoreSummaryJson,
    DateTime CreatedAtUtc,
    string? CommitSha = null,
    string? Branch = null,
    BuildTestResultResponse? BuildTest = null);

/// <summary>QODR-0173 — Worker'ın build/test sonucu. `Outcome`: NotRun | Passed | BuildFailed | TestsFailed | TimedOut.</summary>
public record BuildTestResultResponse(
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
