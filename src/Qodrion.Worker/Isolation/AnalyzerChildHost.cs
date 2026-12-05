using System.Text.Json;
using Qodrion.Worker.Analyzers;

namespace Qodrion.Worker.Isolation;

/// <summary>
/// QODR-0168 — çocuk süreç giriş noktası (<c>dotnet Qodrion.Worker.dll --run-analyzer</c>). stdin'den <see cref="AnalyzerChildRequest"/> okur,
/// TEK bir analyzer'ı çalıştırır, stdout'a <see cref="AnalyzerChildResponse"/> yazar. Çıkış kodu: 0 başarılı, 3 analyzer yönetilen istisna
/// fırlattı, 4 geçersiz istek. Yönetilemeyen çökmeler (StackOverflow, OOM, kill) ana süreci etkilemez; üst süreç bunları çıkış kodu/zaman aşımından anlar.
/// </summary>
public static class AnalyzerChildHost
{
    public const string Flag = "--run-analyzer";
    public const int ExitAnalyzerException = 3;
    public const int ExitInvalidRequest = 4;

    public static async Task<int> RunAsync(TextReader input, TextWriter output, CancellationToken cancellationToken = default)
    {
        AnalyzerChildRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<AnalyzerChildRequest>(await input.ReadToEndAsync(cancellationToken));
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null)
        {
            return ExitInvalidRequest;
        }

        IAnalyzer analyzer;
        try
        {
            analyzer = CreateAnalyzer(request);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await output.WriteAsync(JsonSerializer.Serialize(new AnalyzerChildResponse(null, $"{ex.GetType().Name}: analyzer yaratılamadı")));
            return ExitInvalidRequest;
        }

        var context = new AnalyzerContext(
            request.RootPath, request.TechStack, request.IgnoreRules, request.ChangedFiles is null ? null : new HashSet<string>(request.ChangedFiles));
        try
        {
            var findings = await analyzer.AnalyzeAsync(context, cancellationToken);
            await output.WriteAsync(JsonSerializer.Serialize(new AnalyzerChildResponse(findings, null)));
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await output.WriteAsync(JsonSerializer.Serialize(new AnalyzerChildResponse(null, ex.GetType().Name)));
            return ExitAnalyzerException;
        }
    }

    public static IAnalyzer CreateAnalyzer(AnalyzerChildRequest request)
    {
        if (request.TypeName == typeof(NuGetDependencyAnalyzer).FullName)
        {
            if (!request.LiveCveLookup)
            {
                return new NuGetDependencyAnalyzer();
            }

            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(1, request.CveTimeoutSeconds)) };
            var options = new CveLookupOptions { CacheDirectory = request.CveCacheDirectory, CacheTtlHours = request.CveCacheTtlHours };
            return new NuGetDependencyAnalyzer(enableLiveLookup: true, options.CreateClient(http));
        }

        var assembly = System.Reflection.Assembly.LoadFrom(request.AssemblyPath);
        var type = assembly.GetType(request.TypeName, throwOnError: true)!;
        return (IAnalyzer)Activator.CreateInstance(type)!;
    }
}
