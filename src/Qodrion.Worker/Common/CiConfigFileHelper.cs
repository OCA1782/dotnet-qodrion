namespace Qodrion.Worker.Common;

/// <summary>
/// QODR-0121 — `CiCdAnalyzer` (QD-CICD-001/002) ve `TestDiscoveryAnalyzer`
/// (QD-DOTNET-TEST-004) tarafından paylaşılan, CI config dosyalarını
/// bulan ve içeriklerinde basit anahtar kelime arayan yardımcı. Gerçek
/// bir YAML parser DEĞİLDİR — mevcut analyzer'ların hafif, metin/regex
/// tabanlı tarama deseniyle tutarlı (bkz. `DockerfileAnalyzer` vb.).
/// </summary>
public static class CiConfigFileHelper
{
    public static readonly string[] SecretScanMarkers =
        ["gitleaks", "trufflehog", "secret-scan", "detect-secrets"];

    public static readonly string[] DependencyScanMarkers =
        ["dependabot", "dependency-check", "snyk", "trivy", "--vulnerable"];

    public static readonly string[] TestRunMarkers =
        ["dotnet test", "vstest"];

    public static bool IsCiConfigFile(string filePath)
    {
        var normalized = filePath.Replace('\\', '/');
        var fileName = Path.GetFileName(filePath);
        var extension = Path.GetExtension(filePath);

        if (normalized.Contains("/.github/workflows/", StringComparison.OrdinalIgnoreCase)
            && (extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return fileName.Equals(".gitlab-ci.yml", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("azure-pipelines.yml", StringComparison.OrdinalIgnoreCase);
    }

    public static List<string> FindCiConfigFiles(string rootPath, HashSet<string> ignored) =>
        FileSystemWalker.EnumerateFiles(rootPath, ignored).Where(IsCiConfigFile).ToList();

    public static bool AnyFileContainsAnyMarker(IEnumerable<string> ciConfigFiles, string[] markers)
    {
        foreach (var file in ciConfigFiles)
        {
            string content;
            try
            {
                content = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            if (markers.Any(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }
}
