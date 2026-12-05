using System.Diagnostics;
using System.Text;
using Qodrion.Worker.Common;

namespace Qodrion.Worker.Remediation;

/// <summary>QODR-0175 — dry-run için geçici kopya: kaynak klasöre HİÇBİR ŞEY yazılmaz; yamalar ve build bu kopyada yapılır.</summary>
public static class RemediationSandbox
{
    public static string Create(string sourceRoot)
    {
        var sandbox = Directory.CreateTempSubdirectory("qodrion-dryrun-").FullName;
        foreach (var file in FileSystemWalker.EnumerateFiles(sourceRoot, FileSystemWalker.BuildIgnoreSet(null)))
        {
            var destination = Path.Combine(sandbox, Path.GetRelativePath(sourceRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }

        return sandbox;
    }

    public static void Delete(string sandbox)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(sandbox, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(sandbox, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Geçici klasör temizliği en iyi çabadır.
        }
    }

    /// <summary>Şablon içeriğini (LF, son satır sonu olmayabilir) özgün dosyanın satır sonu biçemine ve son-satır-sonu durumuna getirir.</summary>
    public static string MatchOriginalStyle(string? original, string modified)
    {
        var text = modified.Replace("\r\n", "\n");
        var crlf = original?.Contains("\r\n") == true;
        var endsWithNewline = original is null || original.Length == 0 || original[^1] == '\n';

        if (endsWithNewline && !text.EndsWith('\n'))
        {
            text += "\n";
        }
        else if (!endsWithNewline && text.EndsWith('\n'))
        {
            text = text.TrimEnd('\n');
        }

        return crlf ? text.Replace("\n", "\r\n") : text;
    }

    /// <summary>`git apply --check`: üretilen yama KAYNAK klasöre temiz uygulanır mı? (yazmaz). git yoksa/başlatılamazsa null (kontrol yapılamadı).</summary>
    public static async Task<(bool? Applies, string? Message)> CheckPatchAppliesAsync(string sourceRoot, string patch, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = sourceRoot,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var arg in new[] { "apply", "--check", "--whitespace=nowarn", "-" })
        {
            startInfo.ArgumentList.Add(arg);
        }

        // Üst dizindeki bir depoyu KEŞFETME: yollar her zaman bu klasöre göre çözülür (monorepo alt klasörü).
        startInfo.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar)) ?? sourceRoot;
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";

        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (null, "git bulunamadı; yamanın kaynağa uygulanabilirliği denetlenemedi.");
        }

        using (process)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await process.StandardInput.WriteAsync(patch);
                process.StandardInput.Close();
                var stderr = process.StandardError.ReadToEndAsync(cts.Token);
                _ = process.StandardOutput.ReadToEndAsync(cts.Token);
                await process.WaitForExitAsync(cts.Token);
                return process.ExitCode == 0 ? (true, null) : (false, (await stderr).Trim());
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

                cancellationToken.ThrowIfCancellationRequested();
                return (null, "git apply --check zaman aşımına uğradı.");
            }
            catch (IOException)
            {
                return (null, "git apply --check çalıştırılamadı.");
            }
        }
    }
}
