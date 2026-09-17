namespace Qodrion.Api.Remediation;

/// <summary>
/// v6.1 bölüm 11 — hangi `RuleId`'lerin otomatik remediation'a uygun
/// olduğu. Bilinçli olarak `PolicyLite/BuiltInRuleCatalog`'tan ayrı
/// tutulur — o, policy enable/disable'ı ilgilendirir; bu, remediation
/// şablon eşlemesini. Kapsam daraltması (QODR-0047): 5 "izinli"
/// kategoriden yalnızca belirli bir `RuleId`'ye bağlanabilen 3'ü.
///
/// Not (QODR-0050'de netleşen ek daraltma): `QD-DOTNET-TEST-001`
/// ("proje genelinde test projesi bulunamadı" — proje-seviyesi bir
/// bulgu, `FilePath` belirli bir servis dosyasına değil proje köküne
/// işaret eder) `TestSkeleton` şablonuna dahil edilmedi; bu şablon tek
/// bir sınıf için tek bir test iskeleti üretecek şekilde tasarlandı ve
/// yalnızca `QD-DOTNET-TEST-002` (belirli bir servis için eksik test)
/// ile anlamlı bir eşleşme kuruyor. Bir test PROJESİ iskeleti üretmek
/// "Lite" kapsamının dışında bırakıldı.
/// </summary>
public static class RemediationRuleCatalog
{
    public const string SecretPlaceholderTemplate = "SecretPlaceholder";
    public const string DockerfileUserTemplate = "DockerfileUser";
    public const string TestSkeletonTemplate = "TestSkeleton";
    public const string DockerfileHealthcheckTemplate = "DockerfileHealthcheck";

    private static readonly Dictionary<string, string> RuleIdToTemplate = new(StringComparer.OrdinalIgnoreCase)
    {
        ["QD-DOTNET-SEC-001"] = SecretPlaceholderTemplate,
        ["QD-DOCKER-SEC-001"] = DockerfileUserTemplate,
        ["QD-DOTNET-TEST-002"] = TestSkeletonTemplate,
        // QODR-0083 — 4. şablon; DockerfileUserTemplate ile aynı Worker
        // metoduna (ApplyDockerfileInsertion) dispatch olur (son FROM
        // stage'inden sonra bir direktif ekler).
        ["QD-DOCKER-SEC-002"] = DockerfileHealthcheckTemplate,
    };

    public static bool IsRemediationAllowed(string ruleId) => RuleIdToTemplate.ContainsKey(ruleId);

    public static string? GetTemplateKey(string ruleId) =>
        RuleIdToTemplate.TryGetValue(ruleId, out var template) ? template : null;
}
