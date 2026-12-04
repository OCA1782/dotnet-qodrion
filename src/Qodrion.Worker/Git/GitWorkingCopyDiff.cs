using System.Diagnostics;
using System.Text;
using Qodrion.Worker.Common;

namespace Qodrion.Worker.Git;

public class GitDiffException(string message) : Exception(message);

/// <summary>
/// QODR-0167 — "Differential Scan Lite" (v6.1 §6): Git çalışma kopyası ↔ HEAD farkı. Değişen (staged+unstaged) ve izlenmeyen
/// (untracked, .gitignore dışı) dosyaların KÖKE GÖRE göreli yolları döner; <see cref="ResolveChangedFiles"/> bunları
/// FileSystemWalker'ın ürettiği dosya anahtarlarına eşler (analyzer'lar aynı anahtarla çalışır).
/// HEAD yoksa (hiç commit yok) tüm izlenen/izlenmeyen dosyalar "yeni" sayılır. Git yoksa/depo değilse <see cref="GitDiffException"/>
/// — sessizce Full taramaya DÜŞÜLMEZ (kullanıcı farklı bir kapsam görmüş olurdu).
/// </summary>
public static class GitWorkingCopyDiff
{
    public static async Task<IReadOnlySet<string>> GetChangedRelativePathsAsync(string rootPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        var hasHead = (await RunGitAsync(rootPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cts.Token, allowFailure: true)).ExitCode == 0;
        var changed = new HashSet<string>(StringComparer.Ordinal);

        if (hasHead)
        {
            // --relative: yalnızca bu klasörün altındaki değişiklikler, yollar bu klasöre göre (monorepo alt klasörü desteği)
            AddNulSeparated(changed, (await RunGitAsync(rootPath, ["-c", "core.quotepath=off", "diff", "--name-only", "--relative", "-z", "HEAD"], cts.Token)).StdOut);
            AddNulSeparated(changed, (await RunGitAsync(rootPath, ["-c", "core.quotepath=off", "ls-files", "--others", "--exclude-standard", "-z"], cts.Token)).StdOut);
        }
        else
        {
            AddNulSeparated(changed, (await RunGitAsync(rootPath, ["-c", "core.quotepath=off", "ls-files", "--cached", "--others", "--exclude-standard", "-z"], cts.Token)).StdOut);
        }

        return changed;
    }

    /// <summary>Git'in göreli yollarını, FileSystemWalker'ın (aynı kök + ignore kuralları) ürettiği dosya anahtarlarına eşler.</summary>
    public static HashSet<string> ResolveChangedFiles(string rootPath, IEnumerable<string>? ignoreRules, IReadOnlySet<string> changedRelativePaths)
    {
        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);
        var result = new HashSet<string>();
        foreach (var file in FileSystemWalker.EnumerateFiles(rootPath, ignored))
        {
            var relative = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
            if (changedRelativePaths.Contains(relative))
            {
                result.Add(file);
            }
        }

        return result;
    }

    private static void AddNulSeparated(HashSet<string> target, string output)
    {
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            target.Add(entry.Replace('\\', '/'));
        }
    }

    internal static async Task<(int ExitCode, string StdOut)> RunGitAsync(
        string workingDirectory, string[] arguments, CancellationToken cancellationToken, bool allowFailure = false)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Sahibi başka kullanıcı olan klasörlerde (konteyner mount'u) "dubious ownership" hatasını önler; yalnızca OKUMA yapılır.
        startInfo.Environment["GIT_CONFIG_COUNT"] = "1";
        startInfo.Environment["GIT_CONFIG_KEY_0"] = "safe.directory";
        startInfo.Environment["GIT_CONFIG_VALUE_0"] = "*";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0"; // salt-okunur mount'ta indeks yenileme kilidi yazmaya çalışma

        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new GitDiffException("git başlatılamadı.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new GitDiffException("git bulunamadı; Differential tarama için Worker ortamında git kurulu olmalıdır.");
        }

        using (process)
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Süreç zaten bitmiş: öldürülecek bir şey yok.
                }

                throw;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0 && !allowFailure)
            {
                throw new GitDiffException("Differential tarama için proje yolu geçerli bir Git çalışma kopyası olmalıdır: " + stderr.Trim());
            }

            return (process.ExitCode, stdout);
        }
    }
}
