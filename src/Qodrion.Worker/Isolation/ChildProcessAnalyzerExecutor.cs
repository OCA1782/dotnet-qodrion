using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Analyzers;

namespace Qodrion.Worker.Isolation;

/// <summary>
/// QODR-0168 — her analyzer'ı AYRI süreçte çalıştırır (<c>dotnet Qodrion.Worker.dll --run-analyzer</c>). Korumalar:
/// <list type="bullet">
/// <item><b>Çökme yalıtımı:</b> StackOverflow/OOM/segfault yalnızca çocuğu öldürür → o analyzer <c>Failed</c>, tarama <c>PartialCompleted</c>.</item>
/// <item><b>Zaman aşımı:</b> analyzer başına süre (ve tarama iptali); aşılınca süreç AĞACI öldürülür.</item>
/// <item><b>Bellek sınırı:</b> <c>DOTNET_GCHeapHardLimit</c> (yönetilen yığın → OOM çocuğu düşürür) + çalışma kümesi izleme (yerel bellek).</item>
/// <item><b>Ortam temizliği:</b> Worker'ın RabbitMQ/DB parolaları çocuğa GEÇMEZ (izin listesi).</item>
/// <item><b>Çıktı sınırı:</b> stdout üst sınırı aşılırsa çocuk öldürülür (bellek şişirme saldırısı).</item>
/// </list>
/// Parametresiz kurucusu olmayan (NuGet hariç) analyzer'lar izole edilemez → in-process çalıştırılır (kayıt altında).
/// </summary>
public class ChildProcessAnalyzerExecutor(
    IOptions<AnalyzerIsolationOptions> options, IOptions<CveLookupOptions> cveOptions, ILogger<ChildProcessAnalyzerExecutor> logger) : IAnalyzerExecutor
{
    private static readonly string[] EnvironmentAllowList =
    [
        "PATH", "SystemRoot", "windir", "ComSpec", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "ProgramFiles", "ProgramFiles(x86)", "ProgramData",
        "LANG", "LC_ALL", "QODRION_GITLEAKS_PATH", "SSL_CERT_FILE", "SSL_CERT_DIR", "HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY", "https_proxy", "http_proxy", "no_proxy",
    ];

    private readonly AnalyzerIsolationOptions _options = options.Value;
    private readonly InProcessAnalyzerExecutor _inProcess = new();

    public async Task<AnalyzerRunResult> RunAsync(IAnalyzer analyzer, AnalyzerContext context, CancellationToken cancellationToken)
    {
        var request = TryBuildRequest(analyzer, context);
        if (request is null)
        {
            logger.LogWarning("Analyzer izole edilemedi (parametresiz kurucu yok), in-process çalıştırılıyor: {Analyzer}", analyzer.Name);
            return await _inProcess.RunAsync(analyzer, context, cancellationToken);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.AnalyzerTimeoutSeconds));

        var startInfo = BuildStartInfo();
        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("Süreç başlatılamadı.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogError(ex, "Analyzer çocuk süreci başlatılamadı: {Analyzer}", analyzer.Name);
            return AnalyzerRunResult.Failed(new AnalyzerFailure(analyzer.Name, AnalyzerFailureKinds.Crashed, "Çocuk süreç başlatılamadı."));
        }

        using (process)
        {
            var memoryLimitBytes = ((long)_options.MaxMemoryMb + _options.WorkingSetSlackMb) * 1024 * 1024;
            var maxOutputChars = (long)_options.MaxOutputMb * 1024 * 1024;
            var outputExceeded = false;
            var memoryExceeded = false;

            try
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request));
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Çocuk girdiyi okumadan öldü; aşağıda çıkış koduyla raporlanır.
            }

            var stdout = new StringBuilder();
            var stdoutTask = Task.Run(async () =>
            {
                var buffer = new char[8192];
                int read;
                while ((read = await process.StandardOutput.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    if (stdout.Length + read > maxOutputChars)
                    {
                        outputExceeded = true;
                        KillQuietly(process);
                        return;
                    }

                    stdout.Append(buffer, 0, read);
                }
            });
            var stderrTask = process.StandardError.ReadToEndAsync(); // sınırsız birikmesin: kısa süreçte küçük; ayrıca aşağıda kırpılır

            using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
            var monitor = MonitorMemoryAsync(process, memoryLimitBytes, () => memoryExceeded = true, monitorCts.Token);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw; // tarama zaman aşımı/kapanış: üst katman net bir Timeout sonucuna çevirir
                }

                return AnalyzerRunResult.Failed(new AnalyzerFailure(
                    analyzer.Name, AnalyzerFailureKinds.TimedOut, $"{_options.AnalyzerTimeoutSeconds} saniyede tamamlanmadı."));
            }
            finally
            {
                await monitorCts.CancelAsync();
                try
                {
                    await monitor;
                }
                catch (OperationCanceledException)
                {
                    // İzleyici bilerek iptal edildi (süreç bitti); sonuç etkilenmez.
                }
            }

            await stdoutTask;
            var stderr = Truncate(await stderrTask, 300);

            if (memoryExceeded)
            {
                return AnalyzerRunResult.Failed(new AnalyzerFailure(
                    analyzer.Name, AnalyzerFailureKinds.OutOfMemory, $"Bellek sınırı ({_options.MaxMemoryMb} MB) aşıldı."));
            }

            if (outputExceeded)
            {
                return AnalyzerRunResult.Failed(new AnalyzerFailure(analyzer.Name, AnalyzerFailureKinds.InvalidOutput, $"Çıktı {_options.MaxOutputMb} MB sınırını aştı."));
            }

            return Interpret(analyzer.Name, process.ExitCode, stdout.ToString(), stderr);
        }
    }

    private AnalyzerRunResult Interpret(string name, int exitCode, string stdout, string stderr)
    {
        AnalyzerChildResponse? response = null;
        if (stdout.Length > 0)
        {
            try
            {
                response = JsonSerializer.Deserialize<AnalyzerChildResponse>(stdout);
            }
            catch (JsonException)
            {
                response = null;
            }
        }

        if (exitCode == 0 && response?.Findings is { } findings)
        {
            return AnalyzerRunResult.Success(findings);
        }

        if (response?.Error is { } error)
        {
            // Yönetilen OOM (GCHeapHardLimit aşıldı) ayrı raporlanır.
            var kind = error.StartsWith(nameof(OutOfMemoryException), StringComparison.Ordinal) ? AnalyzerFailureKinds.OutOfMemory : AnalyzerFailureKinds.Exception;
            return AnalyzerRunResult.Failed(new AnalyzerFailure(name, kind, error));
        }

        if (exitCode == 0)
        {
            return AnalyzerRunResult.Failed(new AnalyzerFailure(name, AnalyzerFailureKinds.InvalidOutput, "Çocuk süreç geçersiz çıktı üretti."));
        }

        // StackOverflow (SIGABRT=134 / 0xC00000FD), OOM, segfault, kill: yönetilemeyen çökme.
        var oom = stderr.Contains("OutOfMemory", StringComparison.OrdinalIgnoreCase);
        logger.LogWarning("Analyzer çocuk süreci çöktü: {Analyzer} ExitCode={ExitCode} Stderr={Stderr}", name, exitCode, stderr);
        return AnalyzerRunResult.Failed(new AnalyzerFailure(
            name, oom ? AnalyzerFailureKinds.OutOfMemory : AnalyzerFailureKinds.Crashed, $"Çocuk süreç beklenmedik biçimde sonlandı (çıkış kodu {exitCode})."));
    }

    private AnalyzerChildRequest? TryBuildRequest(IAnalyzer analyzer, AnalyzerContext context)
    {
        var type = analyzer.GetType();
        var isNuGet = analyzer is NuGetDependencyAnalyzer;
        if (!isNuGet && type.GetConstructor(Type.EmptyTypes) is null)
        {
            return null;
        }

        return new AnalyzerChildRequest(
            type.Assembly.Location,
            type.FullName!,
            analyzer is NuGetDependencyAnalyzer { LiveLookupEnabled: true },
            cveOptions.Value.TimeoutSeconds,
            context.RootPath,
            context.TechStack,
            context.IgnoreRules,
            context.ChangedFiles?.ToList(),
            cveOptions.Value.CacheDirectory,
            cveOptions.Value.CacheTtlHours);
    }

    private ProcessStartInfo BuildStartInfo()
    {
        var host = ResolveDotnetHost();
        var startInfo = new ProcessStartInfo(host)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        startInfo.ArgumentList.Add(typeof(AnalyzerChildHost).Assembly.Location);
        startInfo.ArgumentList.Add(AnalyzerChildHost.Flag);

        startInfo.Environment.Clear();
        foreach (var name in EnvironmentAllowList)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                startInfo.Environment[name] = value;
            }
        }

        startInfo.Environment["HOME"] = Path.GetTempPath();
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_GCHeapHardLimit"] = ((long)_options.MaxMemoryMb * 1024 * 1024).ToString("X");
        return startInfo;
    }

    /// <summary>Test host'unda (testhost) <c>Environment.ProcessPath</c> dotnet değildir; <c>DOTNET_HOST_PATH</c> ya da PATH'teki dotnet kullanılır.</summary>
    internal static string ResolveDotnetHost()
    {
        var current = Environment.ProcessPath;
        if (current is not null && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
    }

    private static async Task MonitorMemoryAsync(Process process, long limitBytes, Action onExceeded, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (process.HasExited)
                {
                    return;
                }

                process.Refresh();
                if (process.WorkingSet64 > limitBytes)
                {
                    onExceeded();
                    KillQuietly(process);
                    return;
                }
            }
            catch (InvalidOperationException)
            {
                return; // süreç bitti
            }

            await Task.Delay(250, cancellationToken);
        }
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Zaten bitmiş.
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}
