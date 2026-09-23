using System.Text.Json;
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
    public string Version => "1.0.0";

    private static readonly string[] SecretKeyMarkers = ["apikey", "secret", "token", "clientsecret"];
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
            doc = XDocument.Load(file);
        }
        catch (Exception)
        {
            return;
        }

        foreach (var add in doc.Descendants("connectionStrings").Descendants("add"))
        {
            var value = (string?)add.Attribute("connectionString");
            if (!string.IsNullOrWhiteSpace(value) && HasEmbeddedPassword(value))
            {
                findings.Add(CreateFinding("QD-DOTNET-CONFIG-001", Severity.High, file,
                    "Plain text connection string (password/pwd) tespit edildi."));
            }
        }

        var compilation = doc.Descendants("compilation").FirstOrDefault();
        if (compilation is not null && string.Equals((string?)compilation.Attribute("debug"), "true", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-002", Severity.Medium, file,
                "compilation debug=\"true\" production için risklidir."));
        }

        var customErrors = doc.Descendants("customErrors").FirstOrDefault();
        if (customErrors is not null && string.Equals((string?)customErrors.Attribute("mode"), "Off", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(CreateFinding("QD-DOTNET-CONFIG-002", Severity.Medium, file,
                "customErrors mode=\"Off\" production için risklidir."));
        }

        foreach (var appSetting in doc.Descendants("appSettings").Descendants("add"))
        {
            var key = (string?)appSetting.Attribute("key") ?? string.Empty;
            var value = (string?)appSetting.Attribute("value");
            if (IsSecretLikeKey(key) && !string.IsNullOrWhiteSpace(value) && !IsPlaceholder(value))
            {
                findings.Add(CreateFinding("QD-DOTNET-CONFIG-003", Severity.Medium, file,
                    $"Secret olması gereken '{key}' değeri config içine gömülü."));
            }
        }
    }

    private void AnalyzeJsonConfig(string file, List<Finding> findings)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(file));
        }
        catch (Exception)
        {
            return;
        }

        using (document)
        {
            if (document.RootElement.TryGetProperty("ConnectionStrings", out var connectionStrings)
                && connectionStrings.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in connectionStrings.EnumerateObject())
                {
                    var value = property.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(value) && HasEmbeddedPassword(value))
                    {
                        findings.Add(CreateFinding("QD-DOTNET-CONFIG-001", Severity.High, file,
                            "Plain text connection string (password/pwd) tespit edildi."));
                    }
                }
            }

            WalkJsonForSecretKeys(document.RootElement, file, findings);
        }
    }

    private void WalkJsonForSecretKeys(JsonElement element, string file, List<Finding> findings)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                var value = property.Value.GetString();
                if (IsSecretLikeKey(property.Name) && !string.IsNullOrWhiteSpace(value) && !IsPlaceholder(value))
                {
                    findings.Add(CreateFinding("QD-DOTNET-CONFIG-003", Severity.Medium, file,
                        $"Secret olması gereken '{property.Name}' değeri config içine gömülü."));
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Object)
            {
                WalkJsonForSecretKeys(property.Value, file, findings);
            }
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

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.ConfigDependency,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "config",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Secret placeholder ve environment variable kullanımına geçirin; production config bayraklarını sıkılaştırın.");
}
