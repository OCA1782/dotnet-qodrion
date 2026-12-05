using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-CONFIG-001..003 — connection string, debug flag, secret
/// olması gereken değerlerin config dosyalarına gömülü olması.
/// web.config/app.config (XML) ve appsettings*.json (JSON) dosyalarını
/// hedefler.
/// </summary>
public class ConfigSecurityAnalyzer : IAnalyzer
{
    public string Name => "ConfigSecurityAnalyzer";
    public string Version => "2.0.0";

    private static readonly string[] SecretKeyMarkers = ["apikey", "secret", "token", "clientsecret"];

    /// <summary>QODR-0179 — parola benzeri anahtarlar (Password/Passphrase/Pwd/AccountKey/SharedAccessKey/PrivateKey/Şifre). Değer, sır dedektörüyle aynı yer tutucu/entropi süzgecinden geçer (PasswordPolicy="strict" gibi sözcükler sır sayılmaz).</summary>
    private static readonly string[] PasswordKeyMarkers = ["password", "passphrase", "passwd", "pwd", "accountkey", "sharedaccesskey", "privatekey", "şifre", "sifre", "parola"];
    private static readonly string[] PlaceholderMarkers =
        ["changeme", "xxxxx", "placeholder", "your-secret-here", "replace_with", "example", "dummy"];

    public bool CanAnalyze(ProjectTechStack techStack) => true;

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

            var fileName = Path.GetFileName(file);

            if (fileName.Equals("web.config", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("app.config", StringComparison.OrdinalIgnoreCase))
            {
                AnalyzeXmlConfig(file, findings);
            }
            else if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase))
            {
                AnalyzeBuildSettings(file, findings);
            }
            else if (fileName.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
                && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                AnalyzeJsonConfig(file, findings);
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeXmlConfig(string file, List<Finding> findings)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(file, LoadOptions.SetLineInfo);
        }
        catch (Exception)
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-004", Severity.Low, file,
                "Yapılandırma dosyası ayrıştırılamadı (geçersiz XML); içeriği güvenlik denetiminden geçirilemedi."));
            return;
        }

        foreach (var add in doc.DescendantsLocal("connectionStrings").DescendantsLocal("add"))
        {
            var value = (string?)add.Attribute("connectionString");
            if (!string.IsNullOrWhiteSpace(value) && HasEmbeddedPassword(value))
            {
                findings.Add(CreateFinding("QD-DOTNET-CONFIG-001", Severity.High, file,
                    "Plain text connection string (password/pwd) tespit edildi.", LineOf(add)));
            }
        }

        var compilation = doc.DescendantsLocal("compilation").FirstOrDefault();
        if (compilation is not null && string.Equals((string?)compilation.Attribute("debug"), "true", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-002", Severity.Medium, file,
                "compilation debug=\"true\" production için risklidir."));
        }

        var customErrors = doc.DescendantsLocal("customErrors").FirstOrDefault();
        if (customErrors is not null && string.Equals((string?)customErrors.Attribute("mode"), "Off", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-002", Severity.Medium, file,
                "customErrors mode=\"Off\" production için risklidir."));
        }

        foreach (var appSetting in doc.DescendantsLocal("appSettings").DescendantsLocal("add"))
        {
            var key = (string?)appSetting.Attribute("key") ?? string.Empty;
            var value = (string?)appSetting.Attribute("value");
            if (IsEmbeddedSecret(key, value))
            {
                findings.Add(CreateFinding("QD-DOTNET-CONFIG-003", Severity.Medium, file,
                    $"Secret olması gereken '{key}' değeri config içine gömülü.", LineOf(appSetting)));
            }
        }
    }

    /// <summary>
    /// QODR-0179 — CONFIG-005: üretim derlemesini zayıflatan MSBuild ayarları. <c>Optimize=false</c> koşulsuz ya da Release koşuluyla; Debug koşullu
    /// PropertyGroup'lar bilerek atlanır. <c>EnableUnsafeBinaryFormatterSerialization=true</c> BinaryFormatter'ı geri açar (RCE sınıfı zafiyet).
    /// </summary>
    private void AnalyzeBuildSettings(string file, List<Finding> findings)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(file, LoadOptions.SetLineInfo);
        }
        catch (Exception)
        {
            return; // csproj ayrıştırma hatasını diğer analizörler (EOL/legacy) ilgilendirir; burada CONFIG-004 gürültüsü yok
        }

        foreach (var group in doc.DescendantsLocal("PropertyGroup"))
        {
            var condition = (string?)group.Attribute("Condition") ?? string.Empty;
            var isDebugOnly = condition.Contains("Debug", StringComparison.OrdinalIgnoreCase) && !condition.Contains("Release", StringComparison.OrdinalIgnoreCase);

            foreach (var property in group.Elements())
            {
                var name = property.Name.LocalName;
                var value = property.Value.Trim();
                var propertyCondition = (string?)property.Attribute("Condition") ?? string.Empty;
                var propertyDebugOnly = isDebugOnly || (propertyCondition.Contains("Debug", StringComparison.OrdinalIgnoreCase) && !propertyCondition.Contains("Release", StringComparison.OrdinalIgnoreCase));

                if (name == "Optimize" && value.Equals("false", StringComparison.OrdinalIgnoreCase) && !propertyDebugOnly)
                {
                    findings.Add(CreateFinding("QD-DOTNET-CONFIG-005", Severity.Low, file,
                        "Optimize=false Release/koşulsuz derlemede tanımlı; üretim çıktısı optimize edilmeyecek.", LineOf(property)));
                }
                else if (name == "EnableUnsafeBinaryFormatterSerialization" && value.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(CreateFinding("QD-DOTNET-CONFIG-005", Severity.Medium, file,
                        "EnableUnsafeBinaryFormatterSerialization=true güvensiz BinaryFormatter serileştirmesini yeniden etkinleştiriyor.", LineOf(property)));
                }
            }
        }
    }

    private static int? LineOf(XObject node) => node is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : null;

    /// <summary>Eski işaretçiler (apikey/secret/token) her boş olmayan, yer tutucu olmayan değeri; parola benzeri anahtarlar yalnızca sır gibi görünen değeri bildirir.</summary>
    private static bool IsEmbeddedSecret(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || IsPlaceholder(value))
        {
            return false;
        }

        if (IsSecretLikeKey(key))
        {
            return true;
        }

        return PasswordKeyMarkers.Any(m => key.Contains(m, StringComparison.OrdinalIgnoreCase))
            && GitleaksSecretScanner.IsAcceptableSecretValue(value, key);
    }

    private static readonly JsonDocumentOptions TolerantJson = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private void AnalyzeJsonConfig(string file, List<Finding> findings)
    {
        string text;
        JsonDocument document;
        try
        {
            text = File.ReadAllText(file); // BOM'u ReadAllText atar
            // QODR-0179 — yorumlu / sondaki virgüllü JSON (appsettings'te yaygın) artık sessizce atlanmaz.
            document = JsonDocument.Parse(text, TolerantJson);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-004", Severity.Low, file,
                "Yapılandırma dosyası ayrıştırılamadı (geçersiz JSON); içeriği güvenlik denetiminden geçirilemedi."));
            return;
        }

        using (document)
        {
            var connectionLines = new JsonLineLocator(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("ConnectionStrings", out var connectionStrings)
                && connectionStrings.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in connectionStrings.EnumerateObject())
                {
                    var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(value) && HasEmbeddedPassword(value))
                    {
                        findings.Add(CreateFinding("QD-DOTNET-CONFIG-001", Severity.High, file,
                            "Plain text connection string (password/pwd) tespit edildi.", connectionLines.LineOf(property.Name)));
                    }
                }
            }

            WalkJsonForSecretKeys(document.RootElement, file, findings, new JsonLineLocator(text));
        }
    }

    private void WalkJsonForSecretKeys(JsonElement element, string file, List<Finding> findings, JsonLineLocator lines)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            var line = lines.LineOf(property.Name); // belge sırasıyla ilerler (aynı ad tekrar ederse sıradaki satır)
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                var value = property.Value.GetString();
                if (IsEmbeddedSecret(property.Name, value))
                {
                    findings.Add(CreateFinding("QD-DOTNET-CONFIG-003", Severity.Medium, file,
                        $"Secret olması gereken '{property.Name}' değeri config içine gömülü.", line));
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Object)
            {
                WalkJsonForSecretKeys(property.Value, file, findings, lines);
            }
        }
    }

    /// <summary>JsonDocument satır bilgisi vermez: özellik adlarını belge sırasıyla metinde ileriye doğru arar (yaklaşık ama tekrar eden adlarda sıralı).</summary>
    private sealed class JsonLineLocator(string text)
    {
        private int _position;

        public int? LineOf(string propertyName)
        {
            var needle = "\"" + propertyName + "\"";
            var index = text.IndexOf(needle, _position, StringComparison.Ordinal);
            if (index < 0)
            {
                return null;
            }

            _position = index + needle.Length;
            var line = 1;
            for (var i = 0; i < index; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }

            return line;
        }
    }

    private static bool HasEmbeddedPassword(string connectionString) =>
        connectionString.Contains("password=", StringComparison.OrdinalIgnoreCase)
        || connectionString.Contains("pwd=", StringComparison.OrdinalIgnoreCase);

    private static bool IsSecretLikeKey(string key) =>
        SecretKeyMarkers.Any(marker => key.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static bool IsPlaceholder(string value) =>
        PlaceholderMarkers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase))
        || value.StartsWith("${", StringComparison.Ordinal)
        || value.StartsWith('%');

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title, int? line = null) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.ConfigDependency,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: line,
        LineEnd: line,
        EvidenceType: "config",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Secret placeholder ve environment variable kullanımına geçirin; production config bayraklarını sıkılaştırın.");
}
