using System.Text.Json;
using Qodrion.Api.Data.Entities;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Qodrion.Api.PolicyLite;

/// <summary>QODR-0074 — YAML deserialization/serialization için düz POCO, doğrulanmamış girdi.</summary>
internal sealed class PolicyPackYamlModel
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public List<PolicyPackYamlRuleModel>? Rules { get; set; }
}

internal sealed class PolicyPackYamlRuleModel
{
    public string? RuleId { get; set; }
    public string? Category { get; set; }
    public string? Severity { get; set; }
    public string? Title { get; set; }
    public bool? Enabled { get; set; }
}

public sealed record PolicyPackParsedRule(string RuleId, FindingCategory Category, FindingSeverity Severity, string Title, bool Enabled);

/// <summary>
/// QODR-0074 — bir YAML pack'in başarılı ayrıştırma/doğrulama sonucu, ya da
/// insan-okunur bir hata mesajı. Ham `YamlException`/parse exception'ları
/// hiçbir zaman çağırana sızmaz (bkz. <see cref="PolicyPackYamlSerializer.Parse"/>).
/// </summary>
public sealed class PolicyPackParseResult
{
    public bool Success { get; }
    public string? Error { get; }
    public string? Name { get; }
    public string? Version { get; }
    public IReadOnlyList<PolicyPackParsedRule>? Rules { get; }

    private PolicyPackParseResult(bool success, string? error, string? name, string? version, IReadOnlyList<PolicyPackParsedRule>? rules)
    {
        Success = success;
        Error = error;
        Name = name;
        Version = version;
        Rules = rules;
    }

    public static PolicyPackParseResult Failure(string error) => new(false, error, null, null, null);

    public static PolicyPackParseResult Ok(string name, string version, IReadOnlyList<PolicyPackParsedRule> rules) =>
        new(true, null, name, version, rules);
}

/// <summary>
/// QODR-0074 — v6.1 bölüm 10 "Custom YAML editor" + "Policy import/export"
/// kabiliyetleri için bu görevde sıfırdan tasarlanan YAML şeması:
/// <code>
/// name: My Custom Pack
/// version: "1.0"
/// rules:
///   - ruleId: QD-DOTNET-SEC-001
///     category: Security
///     severity: Critical
///     title: Hardcoded secret detected.
///     enabled: true
/// </code>
/// `category`/`severity`, Api'nin kendi <see cref="FindingCategory"/>/
/// <see cref="FindingSeverity"/> enum'larıyla eşleşmelidir (Worker'a
/// referans verilmez — proje ayrımı ilkesi, bkz. `BuiltInRuleCatalog`).
/// </summary>
public static class PolicyPackYamlSerializer
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public static PolicyPackParseResult Parse(string yaml)
    {
        PolicyPackYamlModel? model;
        try
        {
            model = Deserializer.Deserialize<PolicyPackYamlModel>(yaml);
        }
        catch (YamlException ex)
        {
            return PolicyPackParseResult.Failure($"YAML sözdizimi hatası: {ex.Message}");
        }
        catch (Exception ex)
        {
            return PolicyPackParseResult.Failure($"YAML ayrıştırılamadı: {ex.Message}");
        }

        if (model is null)
        {
            return PolicyPackParseResult.Failure("YAML boş veya geçersiz.");
        }

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            return PolicyPackParseResult.Failure("'name' alanı zorunludur.");
        }

        if (string.IsNullOrWhiteSpace(model.Version))
        {
            return PolicyPackParseResult.Failure("'version' alanı zorunludur.");
        }

        if (model.Rules is null || model.Rules.Count == 0)
        {
            return PolicyPackParseResult.Failure("En az bir kural ('rules') tanımlanmalıdır.");
        }

        var seenRuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsedRules = new List<PolicyPackParsedRule>();

        foreach (var rule in model.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.RuleId))
            {
                return PolicyPackParseResult.Failure("Her kuralın 'ruleId' alanı zorunludur.");
            }

            if (!seenRuleIds.Add(rule.RuleId))
            {
                return PolicyPackParseResult.Failure($"Tekrarlanan ruleId: '{rule.RuleId}'.");
            }

            if (string.IsNullOrWhiteSpace(rule.Title))
            {
                return PolicyPackParseResult.Failure($"'{rule.RuleId}' için 'title' alanı zorunludur.");
            }

            if (rule.Category is null || !Enum.TryParse<FindingCategory>(rule.Category, ignoreCase: true, out var category))
            {
                return PolicyPackParseResult.Failure($"'{rule.RuleId}' için geçersiz category: '{rule.Category}'.");
            }

            if (rule.Severity is null || !Enum.TryParse<FindingSeverity>(rule.Severity, ignoreCase: true, out var severity))
            {
                return PolicyPackParseResult.Failure($"'{rule.RuleId}' için geçersiz severity: '{rule.Severity}'.");
            }

            parsedRules.Add(new PolicyPackParsedRule(rule.RuleId, category, severity, rule.Title, rule.Enabled ?? true));
        }

        return PolicyPackParseResult.Ok(model.Name, model.Version, parsedRules);
    }

    public static string ToYaml(PolicyPack pack)
    {
        var model = new PolicyPackYamlModel
        {
            Name = pack.Name,
            Version = pack.Version,
            Rules = pack.Rules
                .OrderBy(r => r.RuleId, StringComparer.Ordinal)
                .Select(r =>
                {
                    var info = JsonSerializer.Deserialize<BuiltInRule>(r.RuleJson);
                    return new PolicyPackYamlRuleModel
                    {
                        RuleId = r.RuleId,
                        Category = info?.Category.ToString() ?? "Unknown",
                        Severity = info?.Severity.ToString() ?? "Unknown",
                        Title = info?.Title ?? r.RuleId,
                        Enabled = r.IsEnabled,
                    };
                })
                .ToList(),
        };

        return Serializer.Serialize(model);
    }
}
