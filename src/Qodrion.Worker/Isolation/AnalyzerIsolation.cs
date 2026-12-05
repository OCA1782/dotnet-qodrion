using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Isolation;

/// <summary>
/// QODR-0168 — analyzer child-process izolasyonu (v6.1: "Crash ana worker'ı düşürmez"). Varsayılan AÇIK: her analyzer ayrı bir
/// süreçte çalışır; StackOverflow/OOM/sonsuz döngü yalnızca o süreci öldürür, Worker ve diğer analyzer'lar etkilenmez.
/// </summary>
public class AnalyzerIsolationOptions
{
    public const string SectionName = "AnalyzerIsolation";

    /// <summary>false → eski davranış (in-process; yalnızca yönetilen istisnalar yakalanır).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tek bir analyzer'ın azami süresi (sn). Tarama zaman aşımı bunun da üstündedir (daha kısaysa o geçerli).</summary>
    public int AnalyzerTimeoutSeconds { get; set; } = 300;

    /// <summary>Çocuk sürecin yönetilen yığın sınırı (MB; <c>DOTNET_GCHeapHardLimit</c>) — aşılınca OOM çocuğu öldürür. Çalışma kümesi de bu değer + <see cref="WorkingSetSlackMb"/> üzerinde izlenir.</summary>
    public int MaxMemoryMb { get; set; } = 1024;

    public int WorkingSetSlackMb { get; set; } = 512;

    /// <summary>Çocuğun stdout (JSON sonuç) üst sınırı (MB).</summary>
    public int MaxOutputMb { get; set; } = 64;
}

/// <summary>`Kind`: Crashed | TimedOut | OutOfMemory | InvalidOutput | Exception.</summary>
public record AnalyzerFailure(string Analyzer, string Kind, string Message);

public static class AnalyzerFailureKinds
{
    public const string Crashed = "Crashed";
    public const string TimedOut = "TimedOut";
    public const string OutOfMemory = "OutOfMemory";
    public const string InvalidOutput = "InvalidOutput";
    public const string Exception = "Exception";
}

public record AnalyzerRunResult(IReadOnlyList<Finding>? Findings, AnalyzerFailure? Failure)
{
    public static AnalyzerRunResult Success(IReadOnlyList<Finding> findings) => new(findings, null);
    public static AnalyzerRunResult Failed(AnalyzerFailure failure) => new(null, failure);
}

public interface IAnalyzerExecutor
{
    /// <summary>İptal (tarama zaman aşımı/kapanış) <see cref="OperationCanceledException"/> olarak dışarı fırlar; analyzer arızaları sonuçta döner.</summary>
    Task<AnalyzerRunResult> RunAsync(IAnalyzer analyzer, AnalyzerContext context, CancellationToken cancellationToken);
}

/// <summary>Eski davranış: aynı süreçte çalıştırır, yalnızca yönetilen istisnaları yakalar.</summary>
public class InProcessAnalyzerExecutor : IAnalyzerExecutor
{
    public async Task<AnalyzerRunResult> RunAsync(IAnalyzer analyzer, AnalyzerContext context, CancellationToken cancellationToken)
    {
        try
        {
            return AnalyzerRunResult.Success(await analyzer.AnalyzeAsync(context, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return AnalyzerRunResult.Failed(new AnalyzerFailure(analyzer.Name, AnalyzerFailureKinds.Exception, ex.GetType().Name));
        }
    }
}

/// <summary>Çocuk sürece giden istek (stdin, JSON). `AssemblyPath`+`TypeName`: analyzer parametresiz kurucuyla yaratılır; NuGet için canlı OSV bayrağı.</summary>
public record AnalyzerChildRequest(
    string AssemblyPath,
    string TypeName,
    bool LiveCveLookup,
    int CveTimeoutSeconds,
    string RootPath,
    ProjectTechStack TechStack,
    IReadOnlyList<string> IgnoreRules,
    IReadOnlyList<string>? ChangedFiles,
    string? CveCacheDirectory = null,
    int CveCacheTtlHours = 24);

/// <summary>Çocuğun yanıtı (stdout, JSON). `Error` doluysa analyzer yönetilen bir istisna fırlattı (yalnızca istisna TÜRÜ taşınır).</summary>
public record AnalyzerChildResponse(IReadOnlyList<Finding>? Findings, string? Error);
