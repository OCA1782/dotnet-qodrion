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
    public string Version => "1.1.0";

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

        // QODR-0179 — QD-CICD-003: tedarik zinciri riskleri (sabitlenmemiş action, pull_request_target + checkout, write-all, curl|bash).
        foreach (var file in ciConfigFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var risk = FindPipelineRisk(file);
            if (risk is not null)
            {
                findings.Add(CreateFinding("QD-CICD-003", file, $"CI pipeline güvenlik riski: {risk}"));
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static readonly System.Text.RegularExpressions.Regex UnpinnedActionPattern = new(
        @"^\s*-?\s*uses:\s*(?<action>[\w.-]+/[\w./-]+)@(?<ref>[^\s#]+)",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly System.Text.RegularExpressions.Regex PipeToShellPattern = new(
        @"(curl|wget)\b[^\n|]*\|\s*(sudo\s+)?(ba|z)?sh\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>Yorumlar atıldıktan sonra ilk bulunan riski döndürür (dosya başına tek bulgu; en ciddi risk önce).</summary>
    private static string? FindPipelineRisk(string file)
    {
        string content;
        try
        {
            content = CiConfigFileHelper.StripComments(File.ReadAllText(file));
        }
        catch (IOException)
        {
            return null;
        }

        if (content.Contains("pull_request_target", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(content, @"ref:\s*\$\{\{\s*github\.event\.pull_request\.head\.(sha|ref)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            return "pull_request_target tetikleyicisi fork kodunu (PR head) checkout ediyor — güvenilmeyen kod yetkili bağlamda çalışır.";
        }

        if (PipeToShellPattern.IsMatch(content))
        {
            return "betik indirilip doğrudan kabuğa yönlendiriliyor (curl|bash).";
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(content, @"permissions:\s*write-all", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            return "permissions: write-all — GITHUB_TOKEN gereğinden geniş yetkiye sahip.";
        }

        // Üçüncü taraf action bir DAL adına (main/master/latest…) bağlıysa her push'ta içerik değişebilir. Sürüm etiketleri (v4, 1.2.3) yaygın kabul gören
        // bir uzlaşıdır ve gürültü üretmemek için raporlanmaz; tam SHA sabitleme önerisi bilgi olarak KB'de anlatılır. actions/* ve github/* resmî sayılır.
        foreach (System.Text.RegularExpressions.Match match in UnpinnedActionPattern.Matches(content))
        {
            var action = match.Groups["action"].Value;
            var reference = match.Groups["ref"].Value;
            var isFirstParty = action.StartsWith("actions/", StringComparison.OrdinalIgnoreCase) || action.StartsWith("github/", StringComparison.OrdinalIgnoreCase);
            var isVersionLike = System.Text.RegularExpressions.Regex.IsMatch(reference, @"^v?\d", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            if (!isFirstParty && !isVersionLike)
            {
                return $"üçüncü taraf action '{action}@{reference}' değişken bir dala/ref'e bağlı; sürüm etiketine ya da commit SHA'sına sabitleyin.";
            }
        }

        return null;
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
