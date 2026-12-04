using System.Diagnostics;

namespace Qodrion.Worker.Git;

public class GitCloneException(string message) : Exception(message);

public interface IGitCloneExecutor
{
    /// <summary>
    /// `authenticatedUrl`'yi (zaten token gömülü, bkz. `ScanRequested.GitUrl`
    /// doc yorumu) geçici bir klasöre shallow clone eder ve o klasörün yolunu
    /// döner. Çağıran, scan bitince `finally` içinde bu klasörü silmekle
    /// yükümlüdür (bkz. `ScanWorker`).
    /// </summary>
    Task<string> CloneAsync(string authenticatedUrl, string? gitRef, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// QODR-0151 — `git` CLI'yi `Process.Start` ile çağırır (LibGit2Sharp
/// değil — bkz. plan notu). Shallow (`--depth 1`) clone, timeout
/// `process.Kill(entireProcessTree: true)` ile zorlanır. Hata/timeout
/// durumunda stderr `GitUrlRedactor.Redact` ile temizlendikten SONRA
/// exception'a konur — authenticatedUrl/token hiçbir zaman loglanmaz.
/// </summary>
public class GitCloneExecutor(ILogger<GitCloneExecutor> logger, string? tempRoot = null) : IGitCloneExecutor
{
    public async Task<string> CloneAsync(string authenticatedUrl, string? gitRef, TimeSpan timeout, CancellationToken cancellationToken)
    {
        // QODR-0167 — geçici klon kökü enjekte edilebilir (varsayılan: sistem temp). Testler kendi kökünü verir; böylece
        // paylaşılan temp klasörünü sayan/temizleyen paralel testler birbirini bozmaz (flake kök nedeni).
        string tempDir;
        if (string.IsNullOrWhiteSpace(tempRoot))
        {
            tempDir = Directory.CreateTempSubdirectory("qodrion-scan-").FullName;
        }
        else
        {
            Directory.CreateDirectory(tempRoot);
            tempDir = Directory.CreateDirectory(Path.Combine(tempRoot, "qodrion-scan-" + Guid.NewGuid().ToString("N"))).FullName;
        }

        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("clone");
        startInfo.ArgumentList.Add("--depth");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("--single-branch");
        if (!string.IsNullOrWhiteSpace(gitRef))
        {
            startInfo.ArgumentList.Add("--branch");
            startInfo.ArgumentList.Add(gitRef);
        }
        startInfo.ArgumentList.Add(authenticatedUrl);
        startInfo.ArgumentList.Add(tempDir);

        using var process = new Process { StartInfo = startInfo };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            process.Start();
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token);
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                var redacted = GitUrlRedactor.Redact(stderr);
                logger.LogWarning("git clone başarısız oldu (exit code {ExitCode}): {Stderr}", process.ExitCode, redacted);
                CleanupBestEffort(tempDir);
                throw new GitCloneException($"git clone başarısız oldu: {redacted}");
            }

            return tempDir;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            CleanupBestEffort(tempDir);
            throw new GitCloneException($"git clone {timeout.TotalSeconds} saniye zaman aşımına uğradı.");
        }
        catch (GitCloneException)
        {
            throw;
        }
        catch (Exception ex)
        {
            TryKill(process);
            CleanupBestEffort(tempDir);
            throw new GitCloneException(GitUrlRedactor.Redact($"git clone çalıştırılamadı: {ex.Message}"));
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // best-effort — process zaten sonlanmış olabilir.
        }
    }

    private void CleanupBestEffort(string tempDir)
    {
        try
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Başarısız clone sonrası geçici klasör temizlenemedi: {TempDir}", tempDir);
        }
    }
}
