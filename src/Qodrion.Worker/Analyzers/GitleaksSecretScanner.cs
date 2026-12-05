using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-SEC-001 — Hardcoded secret/token/password/private key taraması.
/// QODR-0169: iki katman. (1) <b>Yerleşik kural seti</b> (her zaman): sağlayıcıya özgü token biçimleri (GitHub, Slack, Google, Stripe,
/// SendGrid, npm, Azure AccountKey/SAS, JWT, AWS, özel anahtar), genel sır atamaları (tırnaklı ve .env/ps1/sh/properties gibi dosyalarda tırnaksız),
/// ortam-değişkeni/anahtar-kasası başvurularını (<c>%VAR%</c>, <c>${VAR}</c>, <c>$(VAR)</c>, <c>{{x}}</c>, <c>@Microsoft.KeyVault</c>) ve
/// düşük entropili dolgu değerlerini (<c>aaaaaaaa</c>) eler. (2) <b>Gerçek gitleaks</b> (ikili bulunursa — <c>QODRION_GITLEAKS_PATH</c> ya da PATH):
/// <c>gitleaks dir --redact</c> çıktısı birleştirilir; sır değeri bu sürece HİÇ girmez (--redact; kanıt karması gitleaks parmak izinden).
/// Bulunan secret değeri asla açık olarak Finding içine yazılmaz — yalnızca SHA256 hash'i (EvidenceHash) tutulur.
///
/// Düzeltme (QODR-0055): genel atama deseninin tırnakları zorunludur (değişken/metot-çağrısı atamaları sır sayılmaz).
/// <b>Bilinçli karar:</b> yorum satırındaki gerçek biçimli sırlar ARANIR (yorumlanmış sır repoda hâlâ sızmıştır); yalnızca
/// "yer tutucu" göründüğü için elenir.
/// </summary>
public partial class GitleaksSecretScanner : IAnalyzer
{
    public string Name => "GitleaksSecretScanner";
    public string Version => "2.0.0";

    private readonly bool _useGitleaksCli;

    /// <summary>Varsayılan: gerçek gitleaks ikilisi bulunursa kullanılır (QODR-0169).</summary>
    public GitleaksSecretScanner() : this(useGitleaksCli: true)
    {
    }

    /// <param name="useGitleaksCli">false → yalnızca yerleşik kural seti (deterministik ölçümler/testler: makinede gitleaks olması sonucu değiştirmesin, QODR-0176).</param>
    public GitleaksSecretScanner(bool useGitleaksCli) => _useGitleaksCli = useGitleaksCli;

    private static readonly string[] TextFileExtensions =
        [".cs", ".json", ".config", ".xml", ".yml", ".yaml", ".env", ".txt", ".ini", ".pem", ".key",
         ".ps1", ".sh", ".properties", ".tfvars", ".toml", ".conf", ".cfg", ".csproj", ".props", ".targets",
         // QODR-0179 — Razor/betik/diğer .NET dilleri ve sayfa türleri (kaynak içinde gömülü sırlar kaçmasın)
         ".cshtml", ".razor", ".csx", ".vb", ".fs", ".fsx", ".aspx", ".ascx", ".ashx", ".svc", ".vbhtml"];

    /// <summary>.env/.ini/.properties/betik gibi `ANAHTAR=değer` (tırnaksız) yazılan dosyalar (yaml bilerek dışarıda: `secretName: x` gibi referanslar çok).</summary>
    private static readonly string[] BareAssignmentExtensions = [".env", ".ini", ".properties", ".ps1", ".sh", ".tfvars", ".conf", ".cfg", ".toml"];

    private static readonly string[] PlaceholderMarkers =
        ["changeme", "xxxxx", "placeholder", "your-secret-here", "replace_with", "example", "dummy", "<", "${", "$(", "{{", "@microsoft.keyvault", "yourpassword", "your_password"];

    private static readonly string[] PasswordLikeKeyParts = ["password", "pwd", "passphrase", "passwd", "şifre", "sifre", "parola"];

    public bool CanAnalyze(ProjectTechStack techStack) => true;

    public async Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var seen = new HashSet<(string File, int Line)>();

        foreach (var file in FileSystemWalker.EnumerateFiles(context.RootPath, ignored))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // QODR-0117 — incremental scan: değişmemiş bir dosya bu analyzer file-local olduğu için tekrar taranmaz.
            if (context.ChangedFiles is not null && !context.ChangedFiles.Contains(file))
            {
                continue;
            }

            var extension = Path.GetExtension(file);
            var fileName = Path.GetFileName(file);
            var isEnvFile = fileName.StartsWith(".env", StringComparison.OrdinalIgnoreCase);
            if (!TextFileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && !isEnvFile)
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

            var bare = isEnvFile || BareAssignmentExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < lines.Length; i++)
            {
                var match = FindSecretMatch(lines[i], bare);
                if (match is null)
                {
                    continue;
                }

                seen.Add((file, i + 1));
                findings.Add(CreateFinding(file, i + 1, match.Kind, match.Value, match.Confidence));
            }
        }

        // QODR-0169 — gerçek gitleaks ikilisi varsa onun bulduklarını (aynı dosya+satır dışındakileri) ekle.
        foreach (var hit in _useGitleaksCli ? await GitleaksCli.RunAsync(context.RootPath, cancellationToken) : [])
        {
            var full = Path.GetFullPath(Path.Combine(context.RootPath, hit.File));
            if (IsIgnored(full, context.RootPath, ignored)
                || (context.ChangedFiles is not null && !context.ChangedFiles.Contains(full))
                || !seen.Add((full, hit.StartLine)))
            {
                continue;
            }

            findings.Add(CreateFinding(full, hit.StartLine, $"gitleaks: {hit.RuleId}", hit.Fingerprint, Confidence.High));
        }

        return findings;
    }

    private static bool IsIgnored(string fullPath, string root, HashSet<string> ignored) =>
        Path.GetRelativePath(root, fullPath).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => ignored.Contains(part));

    internal static SecretMatch? FindSecretMatch(string line, bool bareAssignment)
    {
        foreach (var (kind, pattern) in ProviderPatterns)
        {
            var m = pattern.Match(line);
            if (m.Success)
            {
                return new SecretMatch(kind, m.Value, Confidence.High);
            }
        }

        if (PrivateKeyHeaderPattern().IsMatch(line))
        {
            return new SecretMatch("Private Key Header", line.Trim(), Confidence.High);
        }

        var generic = GenericSecretAssignmentPattern().Match(line);
        if (generic.Success)
        {
            var value = generic.Groups["value"].Value;
            return IsAcceptableSecretValue(value, generic.Groups["key"].Value)
                ? new SecretMatch("Generic Secret Assignment", value, Confidence.Medium)
                : null;
        }

        // XML anahtar/değer çifti: <add key="ClearTextPassword" value="abcd1234" /> (NuGet.Config, appSettings).
        var xmlPair = XmlKeyValuePattern().Match(line);
        if (xmlPair.Success)
        {
            return IsAcceptableSecretValue(xmlPair.Groups["value"].Value, xmlPair.Groups["key"].Value)
                ? new SecretMatch("Generic Secret Assignment (XML key/value)", xmlPair.Groups["value"].Value, Confidence.Medium)
                : null;
        }

        if (bareAssignment)
        {
            var bareMatch = BareSecretAssignmentPattern().Match(line);
            if (bareMatch.Success && IsAcceptableSecretValue(bareMatch.Groups["value"].Value, bareMatch.Groups["key"].Value))
            {
                return new SecretMatch("Generic Secret Assignment (unquoted)", bareMatch.Groups["value"].Value, Confidence.Medium);
            }
        }

        return null;
    }

    /// <summary>Yer tutucu/ortam başvurusu/dolgu değilse gerçek sır adayıdır. Parola anahtarlarında 6 karaktere kadar kabul edilir.</summary>
    internal static bool IsAcceptableSecretValue(string value, string key)
    {
        var minLength = PasswordLikeKeyParts.Any(part => key.Contains(part, StringComparison.OrdinalIgnoreCase)) ? 6 : 8;
        if (value.Length < minLength || IsLikelyPlaceholder(value) || IsEnvReference(value))
        {
            return false;
        }

        return ShannonEntropy(value) >= 1.5; // "aaaaaaaa", "11111111", "xxxxxxxx" gibi dolgular
    }

    private static bool IsLikelyPlaceholder(string value) =>
        PlaceholderMarkers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));

    /// <summary><c>%VAR%</c> (Windows/IIS), <c>$VAR</c> — değer yapılandırmada çözülür, gömülü sır değil.</summary>
    private static bool IsEnvReference(string value) =>
        (value.Length > 2 && value[0] == '%' && value[^1] == '%')
        || (value.Length > 1 && value[0] == '$' && value.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_'));

    public static double ShannonEntropy(string value)
    {
        if (value.Length == 0)
        {
            return 0;
        }

        var entropy = 0.0;
        foreach (var group in value.GroupBy(c => c))
        {
            var p = (double)group.Count() / value.Length;
            entropy -= p * Math.Log2(p);
        }

        return entropy;
    }

    private Finding CreateFinding(string filePath, int lineNumber, string kind, string value, Confidence confidence)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        return new Finding(
            RuleId: "QD-DOTNET-SEC-001",
            Title: $"Hardcoded secret tespit edildi ({kind}).",
            Category: FindingCategory.Security,
            Severity: Severity.Critical,
            Confidence: confidence,
            FilePath: filePath,
            LineStart: lineNumber,
            LineEnd: lineNumber,
            EvidenceType: "redacted",
            EvidenceHash: hash,
            AnalyzerName: Name,
            AnalyzerVersion: Version,
            RemediationHint: "Secrets placeholder ve environment variable kullanımına geçirin; değeri koddan/config'den kaldırın.");
    }

    internal sealed record SecretMatch(string Kind, string Value, Confidence Confidence);

    /// <summary>Sağlayıcıya özgü, yüksek güvenli biçimler (tırnak/anahtar adı gerekmez).</summary>
    internal static readonly IReadOnlyList<(string Kind, Regex Pattern)> ProviderPatterns =
    [
        ("AWS Access Key", AwsAccessKeyPattern()),
        ("GitHub Token", GitHubTokenPattern()),
        ("Slack Token", SlackTokenPattern()),
        ("Slack Webhook", SlackWebhookPattern()),
        ("Google API Key", GoogleApiKeyPattern()),
        ("Stripe Key", StripeKeyPattern()),
        ("SendGrid Key", SendGridKeyPattern()),
        ("npm Token", NpmTokenPattern()),
        ("Azure Storage/Service Bus Key", AzureAccountKeyPattern()),
        ("Azure SAS Token", AzureSasPattern()),
        ("JWT", JwtPattern()),
    ];

    [GeneratedRegex("AKIA[0-9A-Z]{16}")]
    private static partial Regex AwsAccessKeyPattern();

    [GeneratedRegex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{36,}\b|\bgithub_pat_[A-Za-z0-9_]{50,}\b")]
    private static partial Regex GitHubTokenPattern();

    [GeneratedRegex(@"\bxox[abprs]-[A-Za-z0-9-]{10,}\b")]
    private static partial Regex SlackTokenPattern();

    [GeneratedRegex(@"https://hooks\.slack\.com/services/T[A-Z0-9]+/B[A-Z0-9]+/[A-Za-z0-9]{20,}")]
    private static partial Regex SlackWebhookPattern();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z_-]{35}\b")]
    private static partial Regex GoogleApiKeyPattern();

    [GeneratedRegex(@"\b[sr]k_(?:live|test)_[0-9A-Za-z]{16,}\b")]
    private static partial Regex StripeKeyPattern();

    [GeneratedRegex(@"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}\b")]
    private static partial Regex SendGridKeyPattern();

    [GeneratedRegex(@"\bnpm_[A-Za-z0-9]{36}\b")]
    private static partial Regex NpmTokenPattern();

    [GeneratedRegex(@"(?i)\b(?:AccountKey|SharedAccessKey)\s*=\s*[A-Za-z0-9+/]{20,}={0,2}")]
    private static partial Regex AzureAccountKeyPattern();

    [GeneratedRegex(@"[?&]sig=[A-Za-z0-9%+/=]{20,}")]
    private static partial Regex AzureSasPattern();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"-----BEGIN ([A-Z]+ )?PRIVATE KEY-----")]
    private static partial Regex PrivateKeyHeaderPattern();

    [GeneratedRegex(
        """(?i)(?<key>api[_-]?key|apikey|account[_-]?key|shared[_-]?access[_-]?key|secret|client[_-]?secret|token|password|passwd|passphrase|pwd|cleartextpassword|şifre|sifre|parola)["']?\s*[:=]\s*(?<quote>["'])(?<value>[^"']{6,})\k<quote>""")]
    private static partial Regex GenericSecretAssignmentPattern();

    [GeneratedRegex(
        """(?i)\bkey\s*=\s*["'](?<key>[^"']*(?:password|passwd|pwd|passphrase|secret|token|apikey|api_key)[^"']*)["']\s+value\s*=\s*(?<quote>["'])(?<value>[^"']{6,})\k<quote>""")]
    private static partial Regex XmlKeyValuePattern();

    /// <summary>`.env` tarzı: <c>DB_PASSWORD=abc12345</c>, <c>export API_KEY=...</c> (tırnaksız); anahtar adı yalnızca <c>_key/_value</c> eklerini kabul eder (<c>secretName</c> gibi başvurular elenir).</summary>
    [GeneratedRegex(
        """(?im)^\s*(?:export\s+)?\$?[A-Za-z0-9_.-]*?(?<key>api[_-]?key|apikey|secret|client[_-]?secret|token|password|passwd|passphrase|pwd)(?:[_-]?(?:key|value|string))?\s*[:=]\s*(?<value>[^\s"'#;]{6,})\s*$""")]
    private static partial Regex BareSecretAssignmentPattern();
}

/// <summary>QODR-0169 — gerçek gitleaks ikilisinin (opsiyonel) çalıştırılması. Sır değeri bu sürece girmez: <c>--redact</c> + parmak izi.</summary>
public static class GitleaksCli
{
    public const string PathEnvironmentVariable = "QODRION_GITLEAKS_PATH";

    public record Hit(string RuleId, string File, int StartLine, string Fingerprint);

    public static string ResolveBinary()
    {
        var configured = Environment.GetEnvironmentVariable(PathEnvironmentVariable);
        return string.IsNullOrWhiteSpace(configured) ? "gitleaks" : configured;
    }

    public static async Task<IReadOnlyList<Hit>> RunAsync(string rootPath, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        var report = Path.Combine(Path.GetTempPath(), $"qodrion-gitleaks-{Guid.NewGuid():N}.json");
        try
        {
            var startInfo = new ProcessStartInfo(ResolveBinary())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in new[] { "dir", rootPath, "--report-format", "json", "--report-path", report, "--redact", "--no-banner", "--exit-code", "0", "--log-level", "error" })
            {
                startInfo.ArgumentList.Add(arg);
            }

            Process process;
            try
            {
                process = Process.Start(startInfo) ?? throw new InvalidOperationException();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return []; // ikili yok: yalnızca yerleşik kural seti
            }

            using (process)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(120));
                try
                {
                    var drain = Task.WhenAll(process.StandardOutput.ReadToEndAsync(cts.Token), process.StandardError.ReadToEndAsync(cts.Token));
                    await process.WaitForExitAsync(cts.Token);
                    await drain;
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
                    return []; // yalnızca gitleaks zaman aşımına uğradı: yerleşik sonuçlar yeterli (fail-open)
                }

                if (process.ExitCode != 0 || !File.Exists(report))
                {
                    return [];
                }
            }

            return Parse(await File.ReadAllTextAsync(report, cancellationToken));
        }
        finally
        {
            try
            {
                File.Delete(report);
            }
            catch (IOException)
            {
                // Geçici rapor silinemedi; sır içermez (--redact).
            }
        }
    }

    /// <summary>gitleaks JSON raporu (dizi): RuleID, File, StartLine, Fingerprint. Bozuk/boş rapor → boş.</summary>
    public static IReadOnlyList<Hit> Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var hits = new List<Hit>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("RuleID", out var rule) && item.TryGetProperty("File", out var file) && item.TryGetProperty("StartLine", out var line)
                    && rule.GetString() is { Length: > 0 } ruleId && file.GetString() is { Length: > 0 } filePath && line.TryGetInt32(out var startLine))
                {
                    var fingerprint = item.TryGetProperty("Fingerprint", out var fp) ? fp.GetString() ?? string.Empty : string.Empty;
                    hits.Add(new Hit(ruleId, filePath, startLine, $"{ruleId}:{filePath}:{startLine}:{fingerprint}"));
                }
            }

            return hits;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
