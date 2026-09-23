using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOCKER-SEC-001..003 — satır bazlı basit Dockerfile taraması.
/// Multi-stage build'lerde yalnızca son (runtime) stage değerlendirilir.
/// </summary>
public class DockerfileAnalyzer : IAnalyzer
{
    public string Name => "DockerfileAnalyzer";
    public string Version => "1.0.0";

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasDockerfile;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

        foreach (var file in FileSystemWalker.EnumerateFiles(context.RootPath, ignored))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // QODR-0117 — incremental scan: bkz. GitleaksSecretScanner'daki aynı yorum.
            if (context.ChangedFiles is not null && !context.ChangedFiles.Contains(file))
            {
                continue;
            }

            if (!Path.GetFileName(file).Equals("Dockerfile", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AnalyzeDockerfile(file, findings);
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeDockerfile(string file, List<Finding> findings)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(file);
        }
        catch (IOException)
        {
            return;
        }

        var fromLineIndices = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("FROM", StringComparison.OrdinalIgnoreCase))
            {
                fromLineIndices.Add(i);
            }
        }

        if (fromLineIndices.Count == 0)
        {
            return;
        }

        var lastStageStart = fromLineIndices[^1];
        var lastStageLines = lines.Skip(lastStageStart).ToArray();

        var lastFromLine = lines[lastStageStart].Trim();
        var image = lastFromLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? string.Empty;
        if (image.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) || !image.Contains(':'))
        {
            findings.Add(CreateFinding("QD-DOCKER-SEC-003", Severity.Medium, file,
                $"Güvensiz/etiketsiz base image kullanılıyor: {image}."));
        }

        var hasUser = lastStageLines.Any(l => l.TrimStart().StartsWith("USER", StringComparison.OrdinalIgnoreCase));
        if (!hasUser)
        {
            findings.Add(CreateFinding("QD-DOCKER-SEC-001", Severity.High, file,
                "Dockerfile son stage'de USER direktifi tanımlı değil (root user kullanılıyor)."));
        }

        var hasHealthcheck = lastStageLines.Any(l => l.TrimStart().StartsWith("HEALTHCHECK", StringComparison.OrdinalIgnoreCase));
        if (!hasHealthcheck)
        {
            findings.Add(CreateFinding("QD-DOCKER-SEC-002", Severity.Medium, file,
                "Dockerfile son stage'de HEALTHCHECK direktifi tanımlı değil."));
        }
    }

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.DockerCi,
        Severity: severity,
        Confidence: Confidence.High,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "config",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Dockerfile'a USER, HEALTHCHECK ekleyin ve sabit sürümlü base image kullanın.");
}
