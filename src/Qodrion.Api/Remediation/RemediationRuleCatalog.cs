namespace Qodrion.Api.Remediation;

/// <summary>
/// v6.1 bölüm 11 — hangi `RuleId`'lerin otomatik remediation'a uygun
/// olduğu. Bilinçli olarak `PolicyLite/BuiltInRuleCatalog`'tan ayrı
/// tutulur — o, policy enable/disable'ı ilgilendirir; bu, remediation
/// şablon eşlemesini. Kapsam daraltması (QODR-0047): 5 "izinli"
/// kategoriden yalnızca belirli bir `RuleId`'ye bağlanabilen 3'ü.
/// </summary>
public static class RemediationRuleCatalog
{
    public const string SecretPlaceholderTemplate = "SecretPlaceholder";
    public const string DockerfileUserTemplate = "DockerfileUser";
    public const string TestSkeletonTemplate = "TestSkeleton";

    private static readonly Dictionary<string, string> RuleIdToTemplate = new(StringComparer.OrdinalIgnoreCase)
    {
        ["QD-DOTNET-SEC-001"] = SecretPlaceholderTemplate,
        ["QD-DOCKER-SEC-001"] = DockerfileUserTemplate,
        ["QD-DOTNET-TEST-001"] = TestSkeletonTemplate,
        ["QD-DOTNET-TEST-002"] = TestSkeletonTemplate,
    };

    public static bool IsRemediationAllowed(string ruleId) => RuleIdToTemplate.ContainsKey(ruleId);

    public static string? GetTemplateKey(string ruleId) =>
        RuleIdToTemplate.TryGetValue(ruleId, out var template) ? template : null;
}
