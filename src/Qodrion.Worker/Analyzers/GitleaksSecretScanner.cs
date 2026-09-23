using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-SEC-001 — Hardcoded secret/token/password/private key taraması.
/// Gerçek `gitleaks` CLI'sine bağımlı değildir (bkz. QODR-0011 teknik
/// notu); bilinen pattern'lere dayalı dahili bir tarayıcıdır. Bulunan
/// secret değeri asla açık olarak Finding içine yazılmaz — yalnızca
/// SHA256 hash'i (EvidenceHash) tutulur.
///
/// Düzeltme (QODR-0055, gerçek repo doğrulamasında keşfedildi):
/// `GenericSecretAssignmentPattern`'in değer tarafındaki tırnak
/// işaretleri eskiden opsiyoneldi (`["']?`) — bu, 5 gerçek açık kaynak
/// .NET reposunda Critical/High bulguların ~%90'ının yanlış pozitif
/// olmasına yol açtı: `var cancellationToken = cts.Token;`,
/// `var token = tokenHandler.CreateToken(...)`, `_accessToken =
/// accessToken;` gibi değişken/metot-çağrısı atamaları (tırnaksız,
/// literal olmayan değerler) da eşleşiyordu. Tırnaklar artık zorunlu
/// (`(?&lt;quote&gt;["'])...\k&lt;quote&gt;`) — yalnızca gerçek string
/// literal'ler (JSON/XML/C# tırnaklı değerler) eşleşir.
/// </summary>
public partial class GitleaksSecretScanner : IAnalyzer
{
    public string Name => "GitleaksSecretScanner";
    public string Version => "1.0.0";

    private static readonly string[] TextFileExtensions =
        [".cs", ".json", ".config", ".xml", ".yml", ".yaml", ".env", ".txt", ".ini", ".pem", ".key"];

    private static readonly string[] PlaceholderMarkers =
        ["changeme", "xxxxx", "placeholder", "your-secret-here", "replace_with", "example", "dummy", "<", "${"];

    public bool CanAnalyze(ProjectTechStack techStack) => true;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

        foreach (var file in FileSystemWalker.EnumerateFiles(context.RootPath, ignored))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // QODR-0117 — incremental scan: değişmemiş bir dosya bu
            // analyzer file-local olduğu için tekrar taranmaz (bkz.
            // ScanResultConsumer'daki carry-forward mantığı).
            if (context.ChangedFiles is not null && !context.ChangedFiles.Contains(file))
            {
                continue;
            }

            if (!TextFileExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(file);
            }
            catch (IOException)
            {
                continue;
            }

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var match = FindSecretMatch(line);
                if (match is null)
                {
                    continue;
                }

                findings.Add(CreateFinding(file, i + 1, match));
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static SecretMatch? FindSecretMatch(string line)
    {
        if (AwsAccessKeyPattern().IsMatch(line))
        {
            var value = AwsAccessKeyPattern().Match(line).Value;
            return new SecretMatch("AWS Access Key", value);
        }

        if (PrivateKeyHeaderPattern().IsMatch(line))
        {
            return new SecretMatch("Private Key Header", line.Trim());
        }

        var genericMatch = GenericSecretAssignmentPattern().Match(line);
        if (genericMatch.Success)
        {
            var value = genericMatch.Groups["value"].Value;
            if (IsLikelyPlaceholder(value))
            {
                return null;
            }
            return new SecretMatch("Generic Secret Assignment", value);
        }

        return null;
    }

    private static bool IsLikelyPlaceholder(string value) =>
        PlaceholderMarkers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private Finding CreateFinding(string filePath, int lineNumber, SecretMatch match)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(match.Value)));

        return new Finding(
            RuleId: "QD-DOTNET-SEC-001",
            Title: $"Hardcoded secret tespit edildi ({match.Kind}).",
            Category: FindingCategory.Security,
            Severity: Severity.Critical,
            Confidence: Confidence.Medium,
            FilePath: filePath,
            LineStart: lineNumber,
            LineEnd: lineNumber,
            EvidenceType: "redacted",
            EvidenceHash: hash,
            AnalyzerName: Name,
            AnalyzerVersion: Version,
            RemediationHint: "Secrets placeholder ve environment variable kullanımına geçirin; değeri koddan/config'den kaldırın.");
    }

    private sealed record SecretMatch(string Kind, string Value);

    [GeneratedRegex("AKIA[0-9A-Z]{16}")]
    private static partial Regex AwsAccessKeyPattern();

    [GeneratedRegex(@"-----BEGIN ([A-Z]+ )?PRIVATE KEY-----")]
    private static partial Regex PrivateKeyHeaderPattern();

    [GeneratedRegex(
        """(?i)(api[_-]?key|apikey|secret|token|password|pwd)["']?\s*[:=]\s*(?<quote>["'])(?<value>[^"']{8,})\k<quote>""")]
    private static partial Regex GenericSecretAssignmentPattern();
}
