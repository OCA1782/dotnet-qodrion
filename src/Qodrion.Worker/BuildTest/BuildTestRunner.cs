using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Common;

namespace Qodrion.Worker.BuildTest;

public record ProcessSpec(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory, IReadOnlyDictionary<string, string> Environment, TimeSpan Timeout);

public record ProcessOutcome(int ExitCode, string Output, bool TimedOut, bool Started);

/// <summary>Test edilebilirlik için süreç çalıştırma soyutlaması.</summary>
public interface IProcessExecutor
{
    Task<ProcessOutcome> RunAsync(ProcessSpec spec, CancellationToken cancellationToken);
}

public interface IBuildTestRunner
{
    /// <param name="workDirIsDisposable">true ise (geçici git clone) kaynak yerinde build edilir; false ise (kullanıcının kendi klasörü) kaynak geçici bir kopyaya alınır, orijinale bin/obj YAZILMAZ.</param>
    Task<BuildTestResult> RunAsync(string rootPath, IReadOnlyList<string> ignoreRules, bool workDirIsDisposable, CancellationToken cancellationToken);
}

/// <summary>
/// QODR-0173 — taranan kod üzerinde <c>dotnet build</c> + <c>dotnet test</c> (+ kapsam). GÜVENLİK ÖNLEMLERİ (süreç düzeyi — kapsayıcı/VM
/// düzeyi izolasyonun yerini TUTMAZ, bkz. görev belgesi): operatör opt-in'i; Worker ortam değişkenleri (RabbitMQ parolası vb.) çocuk
/// sürece GEÇMEZ (izin listesi); HOME/NuGet önbelleği geçici klasörde; zaman aşımında süreç AĞACI öldürülür; kullanıcının klasörüne
/// yazılmaz (kopya); çıktı sınırlı ve yol maskeli.
/// </summary>
public class BuildTestRunner(IProcessExecutor executor, IOptions<BuildTestOptions> options, ILogger<BuildTestRunner> logger) : IBuildTestRunner
{
    private static readonly string[] EnvironmentAllowList =
        ["PATH", "SystemRoot", "windir", "ComSpec", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "LANG", "LC_ALL"];

    private readonly BuildTestOptions _options = options.Value;

    public async Task<BuildTestResult> RunAsync(string rootPath, IReadOnlyList<string> ignoreRules, bool workDirIsDisposable, CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return BuildTestResult.NotRun("Build/Test bu Worker'da operatör tarafından etkinleştirilmemiş (BuildTest:Enabled=false).");
        }

        var sandboxRoot = Directory.CreateTempSubdirectory("qodrion-buildtest-").FullName;
        var sourceDir = rootPath;
        try
        {
            var env = BuildEnvironment(sandboxRoot);

            var sdk = await executor.RunAsync(new ProcessSpec(_options.DotnetPath, ["--list-sdks"], sandboxRoot, env, TimeSpan.FromSeconds(30)), cancellationToken);
            if (!sdk.Started || sdk.ExitCode != 0 || string.IsNullOrWhiteSpace(sdk.Output))
            {
                return BuildTestResult.NotRun("dotnet SDK bu Worker ortamında bulunamadı (çalışma zamanı imajı yalnızca runtime içerir).");
            }

            if (!workDirIsDisposable)
            {
                sourceDir = Path.Combine(sandboxRoot, "src");
                CopySource(rootPath, sourceDir, ignoreRules);
            }

            var targets = SelectTargets(sourceDir, ignoreRules);
            if (targets.Count == 0)
            {
                return BuildTestResult.NotRun("Build edilecek çözüm/proje (.sln/.slnx/.csproj) bulunamadı.");
            }

            return await BuildAndTestAsync(sourceDir, sandboxRoot, targets, env, cancellationToken);
        }
        finally
        {
            TryDelete(sandboxRoot);
        }
    }

    private async Task<BuildTestResult> BuildAndTestAsync(
        string sourceDir, string sandboxRoot, IReadOnlyList<string> targets, IReadOnlyDictionary<string, string> env, CancellationToken cancellationToken)
    {
        var buildOutput = new StringBuilder();
        int errors = 0, warnings = 0;
        var buildFailed = false;

        foreach (var target in targets)
        {
            var build = await executor.RunAsync(
                new ProcessSpec(_options.DotnetPath, ["build", target, "--nologo", "-v:m", "-nodeReuse:false", "-p:UseSharedCompilation=false"], sourceDir, env,
                    TimeSpan.FromSeconds(_options.BuildTimeoutSeconds)), cancellationToken);

            if (build.TimedOut)
            {
                return new BuildTestResult(BuildTestOutcomes.TimedOut, Reason: $"Build {_options.BuildTimeoutSeconds} saniyede tamamlanmadı.",
                    OutputTail: BuildTestParsers.Tail(build.Output, _options.MaxOutputChars, sourceDir, sandboxRoot));
            }

            var (e, w) = BuildTestParsers.ParseBuildSummary(build.Output);
            errors += e;
            warnings += w;
            if (build.ExitCode != 0)
            {
                buildFailed = true;
                buildOutput.AppendLine(build.Output);
            }
        }

        if (buildFailed)
        {
            return new BuildTestResult(BuildTestOutcomes.BuildFailed, errors, warnings,
                Reason: "dotnet build başarısız oldu.",
                OutputTail: BuildTestParsers.Tail(buildOutput.ToString(), _options.MaxOutputChars, sourceDir, sandboxRoot));
        }

        var resultsDir = Path.Combine(sandboxRoot, "results");
        Directory.CreateDirectory(resultsDir);
        var testOutput = new StringBuilder();
        var testFailedExit = false;

        // Çözüm hedefinde `dotnet test` test projelerini kendisi bulur; tek tek .csproj'larda yalnızca test projeleri çalıştırılır
        // (kütüphane projesine `dotnet test` vermek anlamsız/gürültülü).
        var testTargets = targets.Where(t => !t.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || ProjectDependencyGraph.IsTestProjectFile(t)).ToList();
        foreach (var target in testTargets)
        {
            var test = await executor.RunAsync(
                new ProcessSpec(_options.DotnetPath,
                    ["test", target, "--no-build", "--nologo", "--results-directory", resultsDir, "--logger", "trx", "--collect:XPlat Code Coverage"],
                    sourceDir, env, TimeSpan.FromSeconds(_options.TestTimeoutSeconds)), cancellationToken);

            if (test.TimedOut)
            {
                return new BuildTestResult(BuildTestOutcomes.TimedOut, errors, warnings, Reason: $"Testler {_options.TestTimeoutSeconds} saniyede tamamlanmadı.",
                    OutputTail: BuildTestParsers.Tail(test.Output, _options.MaxOutputChars, sourceDir, sandboxRoot));
            }

            if (test.ExitCode != 0)
            {
                testFailedExit = true;
                testOutput.AppendLine(test.Output);
            }
        }

        var summary = CollectTestSummary(resultsDir);
        var coverage = CollectCoverage(resultsDir);

        // Çıkış kodu != 0 ama TRX'te başarısız test yoksa (ör. test projesi derlenemedi/çalıştırıcı çöktü) yine de başarısızdır.
        if (testFailedExit || summary.Failed > 0)
        {
            return new BuildTestResult(BuildTestOutcomes.TestsFailed, errors, warnings, summary, coverage,
                Reason: summary.Failed > 0 ? $"{summary.Failed} test başarısız." : "dotnet test başarısız oldu.",
                OutputTail: BuildTestParsers.Tail(testOutput.ToString(), _options.MaxOutputChars, sourceDir, sandboxRoot));
        }

        logger.LogInformation("Build/Test geçti: Tests={Total} Coverage={Coverage}", summary.Total, coverage);
        return new BuildTestResult(BuildTestOutcomes.Passed, errors, warnings, summary, coverage);
    }

    private static TestRunSummary CollectTestSummary(string resultsDir) =>
        BuildTestParsers.Sum(Directory.EnumerateFiles(resultsDir, "*.trx", SearchOption.AllDirectories)
            .Select(f => BuildTestParsers.ParseTrx(File.ReadAllText(f)))
            .Where(s => s is not null)
            .Select(s => s!));

    private static double? CollectCoverage(string resultsDir) =>
        // coverlet her raporu iki yere yazar: <results>/<guid>/ ve TRX'in "In/" klasörü; yalnızca GUID klasöründekiler sayılır (çift sayım olmasın).
        BuildTestParsers.CombineCoverage(Directory.EnumerateFiles(resultsDir, "coverage.cobertura.xml", SearchOption.AllDirectories)
            .Where(f => Guid.TryParse(Path.GetFileName(Path.GetDirectoryName(f)), out _))
            .Select(f => BuildTestParsers.ParseCobertura(File.ReadAllText(f)))
            .Where(c => c is not null)
            .Select(c => c!.Value));

    /// <summary>Kökte çözüm dosyası varsa o (tek hedef); yoksa bulunan .csproj'lar (üst sınırla).</summary>
    internal List<string> SelectTargets(string sourceDir, IReadOnlyList<string> ignoreRules)
    {
        var solution = Directory.EnumerateFiles(sourceDir, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (solution is not null)
        {
            return [solution];
        }

        return FileSystemWalker.EnumerateFiles(sourceDir, FileSystemWalker.BuildIgnoreSet(ignoreRules))
            .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(_options.MaxProjects)
            .ToList();
    }

    private static IReadOnlyDictionary<string, string> BuildEnvironment(string sandboxRoot)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in EnvironmentAllowList)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                env[name] = value;
            }
        }

        var home = Path.Combine(sandboxRoot, "home");
        Directory.CreateDirectory(home);
        env["HOME"] = home;
        env["USERPROFILE"] = home;
        env["DOTNET_CLI_HOME"] = home;
        env["NUGET_PACKAGES"] = Path.Combine(sandboxRoot, "nuget");
        env["TEMP"] = sandboxRoot;
        env["TMP"] = sandboxRoot;
        env["TMPDIR"] = sandboxRoot;
        env["DOTNET_NOLOGO"] = "1";
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        env["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        env["DOTNET_CLI_UI_LANGUAGE"] = "en";
        env["VSLANG"] = "1033";
        env["MSBUILDDISABLENODEREUSE"] = "1";
        return env;
    }

    private static void CopySource(string from, string to, IReadOnlyList<string> ignoreRules)
    {
        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);
        foreach (var file in FileSystemWalker.EnumerateFiles(from, ignored))
        {
            var destination = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }

        Directory.CreateDirectory(to);
    }

    private static void TryDelete(string path)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(f, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception)
        {
            // Geçici klasör temizliği en iyi çabadır; sonucu etkilemez.
        }
    }
}

/// <summary>Gerçek <see cref="Process"/> yürütücüsü: ortam TEMİZLENİR (yalnızca spec.Environment), zaman aşımında süreç ağacı öldürülür, çıktı sınırlı biriktirilir.</summary>
public class ProcessExecutor : IProcessExecutor
{
    private const int MaxCapturedChars = 200_000;

    public async Task<ProcessOutcome> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(spec.FileName)
        {
            WorkingDirectory = spec.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in spec.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment.Clear();
        foreach (var (key, value) in spec.Environment)
        {
            startInfo.Environment[key] = value;
        }

        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("Süreç başlatılamadı.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new ProcessOutcome(-1, ex.Message, TimedOut: false, Started: false);
        }

        using (process)
        {
            process.StandardInput.Close();
            var output = new StringBuilder();
            var gate = new object();
            void Append(string? line)
            {
                if (line is null)
                {
                    return;
                }

                lock (gate)
                {
                    if (output.Length < MaxCapturedChars)
                    {
                        output.AppendLine(line);
                    }
                }
            }

            process.OutputDataReceived += (_, e) => Append(e.Data);
            process.ErrorDataReceived += (_, e) => Append(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(spec.Timeout);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
                process.WaitForExit(); // asenkron çıktı akışlarının boşalmasını bekle
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Süreç zaten bitmiş.
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                lock (gate)
                {
                    return new ProcessOutcome(-1, output.ToString(), TimedOut: true, Started: true);
                }
            }

            lock (gate)
            {
                return new ProcessOutcome(process.ExitCode, output.ToString(), TimedOut: false, Started: true);
            }
        }
    }
}
