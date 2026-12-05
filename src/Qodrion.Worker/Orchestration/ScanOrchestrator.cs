using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Isolation;

namespace Qodrion.Worker.Orchestration;

/// <summary>
/// v6.1 bölüm 9/14 — QODR-0008'in fingerprint akışını genişletir: aynı
/// <see cref="ProjectFingerprintScanner"/> ile tech stack çıkarır, ardından
/// Sprint 2'nin tüm analyzer'larını (`CanAnalyze()` true dönenler) çalıştırır.
/// Bir analyzer exception fırlatırsa diğerlerini engellemez; bu durum
/// <see cref="ScanOrchestrationResult.FailedAnalyzers"/> üzerinden raporlanır
/// ve çağıran taraf (ScanWorker) sonucu PartialCompleted olarak işaretler.
/// </summary>
public static class ScanOrchestrator
{
    public static readonly IReadOnlyList<IAnalyzer> DefaultAnalyzers =
    [
        new GitleaksSecretScanner(),
        new ConfigSecurityAnalyzer(),
        new NuGetDependencyAnalyzer(),
        new LegacyDotNetAnalyzer(),
        new RoslynArchitectureAnalyzer(),
        new SecurityAnalyzer(),
        new DockerfileAnalyzer(),
        new TestDiscoveryAnalyzer(),
        new MaintainabilityAnalyzer(),
        new CiCdAnalyzer(),
    ];

    public static async Task<ScanOrchestrationResult> RunAsync(
        string rootPath,
        IEnumerable<string>? ignoreRules,
        IReadOnlyList<IAnalyzer>? analyzers = null,
        IReadOnlySet<string>? changedFiles = null,
        CancellationToken cancellationToken = default,
        IAnalyzerExecutor? executor = null)
    {
        var ignoreRulesArray = (ignoreRules ?? []).ToArray();
        var fingerprint = ProjectFingerprintScanner.Scan(rootPath, ignoreRulesArray);

        if (!fingerprint.Supported || fingerprint.TechStack is null)
        {
            return new ScanOrchestrationResult(false, fingerprint.Reason, null, [], []);
        }

        var context = new AnalyzerContext(rootPath, fingerprint.TechStack, ignoreRulesArray, changedFiles);
        var findings = new List<Finding>();
        var failedAnalyzers = new List<string>();
        var failures = new List<AnalyzerFailure>();
        // QODR-0168 — varsayılan in-process (testler/eski çağıranlar); ScanWorker izole (child-process) yürütücü verir.
        executor ??= new InProcessAnalyzerExecutor();

        foreach (var analyzer in analyzers ?? DefaultAnalyzers)
        {
            // QODR-0115 — bir zaman aşımı/iptal, "başarısız analyzer" olarak
            // yutulmamalı; çağıran taraf (ScanWorker) bunu net bir Timeout
            // sonucuna çevirebilsin diye temiz bir şekilde dışarı fırlatılır.
            cancellationToken.ThrowIfCancellationRequested();

            if (!analyzer.CanAnalyze(fingerprint.TechStack))
            {
                continue;
            }

            // İptal (tarama zaman aşımı) yürütücüden OperationCanceledException olarak çıkar ve burada da yutulmaz.
            var run = await executor.RunAsync(analyzer, context, cancellationToken);
            if (run.Failure is { } failure)
            {
                failedAnalyzers.Add(analyzer.Name);
                failures.Add(failure);
            }
            else
            {
                findings.AddRange(run.Findings!);
            }
        }

        return new ScanOrchestrationResult(true, null, fingerprint.TechStack, DeduplicateSecretFindings(findings), failedAnalyzers, failures);
    }

    /// <summary>
    /// QODR-0179 — AYNI sır için iki analizör iki bulgu üretiyordu (sır tarayıcı SEC-001 + yapılandırma CONFIG-001/003). Aynı dosya ve AYNI SATIRDA
    /// SEC-001 varsa CONFIG-001/003 kopyası elenir (SEC-001 kanıt karması taşır ve daha ciddidir). Satır bilgisi olmayan CONFIG bulguları dokunulmaz:
    /// farklı sırları gizleme riski alınmaz.
    /// </summary>
    public static List<Finding> DeduplicateSecretFindings(IReadOnlyList<Finding> findings)
    {
        var secretLines = findings
            .Where(f => f.RuleId == "QD-DOTNET-SEC-001" && f.LineStart is not null)
            .Select(f => (f.FilePath, f.LineStart))
            .ToHashSet();

        return findings
            .Where(f => !(f.RuleId is "QD-DOTNET-CONFIG-001" or "QD-DOTNET-CONFIG-003" && f.LineStart is not null && secretLines.Contains((f.FilePath, f.LineStart))))
            .ToList();
    }
}

public record ScanOrchestrationResult(
    bool Supported,
    string? Reason,
    ProjectTechStack? TechStack,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<string> FailedAnalyzers,
    IReadOnlyList<AnalyzerFailure>? Failures = null)
{
    public bool HasPartialFailure => FailedAnalyzers.Count > 0;
}
