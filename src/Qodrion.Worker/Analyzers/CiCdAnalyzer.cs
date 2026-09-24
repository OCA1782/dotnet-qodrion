using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-CICD-001/002 — v6.1 PRD kapsam boşluğu (QODR-0121). CI config
/// dosyalarının (GitHub Actions/GitLab CI/Azure Pipelines) secret-scan
/// ve dependency-scan adımı içerip içermediğini kontrol eder. Hiç CI
/// dosyası yoksa hiçbir bulgu üretilmez — bu, "CI var ama bir adımı
/// eksik" durumunu hedefler, "hiç CI yok" ayrı bir kural değildir.
/// Whole-project'tir (ChangedFiles'tan etkilenmez): CI dosyalarının
/// TAMAMI birlikte değerlendirilir, tek bir dosyanın değişmemiş olması
/// sonucu etkilemez.
/// </summary>
public class CiCdAnalyzer : IAnalyzer
{
    public string Name => "CiCdAnalyzer";
    public string Version => "1.0.0";

    public bool CanAnalyze(ProjectTechStack techStack) => true;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var ciConfigFiles = CiConfigFileHelper.FindCiConfigFiles(context.RootPath, ignored);

        if (ciConfigFiles.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<Finding>>(findings);
        }

        if (!CiConfigFileHelper.AnyFileContainsAnyMarker(ciConfigFiles, CiConfigFileHelper.SecretScanMarkers))
        {
            findings.Add(CreateFinding("QD-CICD-001", ciConfigFiles[0],
                "CI pipeline'ında secret-scan adımı (gitleaks/trufflehog/detect-secrets vb.) tespit edilemedi."));
        }

        if (!CiConfigFileHelper.AnyFileContainsAnyMarker(ciConfigFiles, CiConfigFileHelper.DependencyScanMarkers))
        {
            findings.Add(CreateFinding("QD-CICD-002", ciConfigFiles[0],
                "CI pipeline'ında dependency-scan adımı (dependabot/snyk/trivy vb.) tespit edilemedi."));
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private Finding CreateFinding(string ruleId, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.DockerCi,
        Severity: Severity.Medium,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "config",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "CI pipeline'ına ilgili tarama adımını (secret-scan/dependency-scan) ekleyin.");
}
