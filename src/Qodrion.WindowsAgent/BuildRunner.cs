using System.Diagnostics;
using System.Text;

namespace Qodrion.WindowsAgent;

/// <summary>
/// QODR-0057 — smoke-test seviyesi build çalıştırıcı: `dotnet build`'i
/// (MSBuild) bir alt process olarak çalıştırıp exit code + tanılama
/// satırlarını (dosya:satır + hata kodu + mesaj) parse eder. Derin
/// semantic/`MSBuildWorkspace` analizi yapmaz (Faz 2). Derleyici
/// çıktısı yalnızca tanılama metadata'sı içerir — asla ham kaynak kod
/// satırı içermez (varsayılan `dotnet build`/MSBuild davranışı).
/// </summary>
public static class BuildRunner
{
    private const int MaxDiagnosticLines = 10;

    public static async Task<BuildRunResult> RunAsync(string projectPath, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            ArgumentList = { "build", projectPath, "--nologo", "-v", "quiet" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = new Process { StartInfo = startInfo };
        var output = new StringBuilder();

        process.OutputDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode == 0)
        {
            return new BuildRunResult("Succeeded", ErrorCount: 0, DiagnosticsSummary: null);
        }

        var errorLines = output.ToString()
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var summary = errorLines.Count > 0
            ? string.Join(Environment.NewLine, errorLines.Take(MaxDiagnosticLines))
            : null;

        return new BuildRunResult("Failed", errorLines.Count, summary);
    }
}

public record BuildRunResult(string Status, int ErrorCount, string? DiagnosticsSummary);
