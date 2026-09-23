namespace Qodrion.Api.Scans;

/// <summary>
/// Gerçek proje yolu DB'ye hiç yazılmaz (QODR-0007 ilkesi); bu nedenle her
/// scan talebinde tekrar taşınır. MVP'de yalnızca "Full Scan" desteklenir.
/// QODR-0115 — `EnabledAnalyzers` null/boşsa tüm analyzer'lar çalışır
/// (geriye dönük uyumlu, bkz. `KnownAnalyzerNames`); `TimeoutSeconds`
/// verilirse 10-3600 aralığında olmalıdır.
/// </summary>
public record StartScanRequest(string Path, IReadOnlyList<string>? EnabledAnalyzers = null, int? TimeoutSeconds = null);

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
    ];
}

public record ScanRunResponse(
    Guid Id,
    Guid ProjectId,
    string Status,
    string Profile,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    string? ScoreSummaryJson,
    DateTime CreatedAtUtc);
