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

        // QODR-0179 — Jenkins/CircleCI/Bitbucket de tanınır (eskiden "tanınmaz" olduğundan o CI'larda secret/dependency-scan denetimi hiç yapılmıyordu).
        if (normalized.Contains("/.circleci/", StringComparison.OrdinalIgnoreCase)
            && (extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return fileName.Equals(".gitlab-ci.yml", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("azure-pipelines.yml", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("Jenkinsfile", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("bitbucket-pipelines.yml", StringComparison.OrdinalIgnoreCase);
    }

    public static List<string> FindCiConfigFiles(string rootPath, HashSet<string> ignored) =>
        FileSystemWalker.EnumerateFiles(rootPath, ignored).Where(IsCiConfigFile).ToList();

    /// <summary>YAML/Groovy yorumlarını atar: satır başı <c>#</c> (ya da <c>//</c> — Jenkinsfile) ve boşluktan sonra gelen <c>#</c> (tırnak içindekiler korunur).</summary>
    public static string StripComments(string content)
    {
        var builder = new System.Text.StringBuilder(content.Length);
        foreach (var rawLine in content.Split('\n'))
        {
            var trimmed = rawLine.TrimStart();
            if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var cut = rawLine.Length;
            char? quote = null;
            for (var i = 0; i < rawLine.Length; i++)
            {
                var c = rawLine[i];
                if (quote is null && (c == '"' || c == '\''))
                {
                    quote = c;
                }
                else if (quote == c)
                {
                    quote = null;
                }
                else if (quote is null && c == '#' && i > 0 && char.IsWhiteSpace(rawLine[i - 1]))
                {
                    cut = i;
                    break;
                }
            }

            builder.Append(rawLine, 0, cut).Append('\n');
        }

        return builder.ToString();
    }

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

            // QODR-0179 — yorum satırındaki anahtar kelime ("# TODO: gitleaks ekle") tarama adımı SAYILMAZ (yanlış negatif).
            var active = StripComments(content);
            if (markers.Any(marker => active.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }
}
