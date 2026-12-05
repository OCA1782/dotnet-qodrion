using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.PolicyLite;

public record BuiltInRule(string RuleId, FindingCategory Category, FindingSeverity Severity, string Title);

/// <summary>
/// `Qodrion.Worker`'daki analyzer'ların ürettiği tüm `RuleId`'lerin
/// Api'ye ait bağımsız bir kopyası — Api, Worker'a referans vermez
/// (proje ayrımı ilkesi, bkz. QODR-0008/0012 kararları).
/// 20 P0 kural (Architecture 5, Security 5, Config/Dependency 5,
/// Legacy 5) + `DockerfileAnalyzer` (3) ve `TestDiscoveryAnalyzer`'ın
/// (3) ürettiği P1 kurallar + QODR-0121'in `MaintainabilityAnalyzer`
/// (5), `CiCdAnalyzer` (2) ve `TestDiscoveryAnalyzer`'a eklenen (2)
/// kuralları + QODR-0112'nin canlı OSV.dev sorgusunun ürettiği
/// `QD-DOTNET-DEP-003` (QODR-0139'da eklendi — analyzer QODR-0112'den
/// beri bu RuleId'yi üretiyordu ama katalogda hiç yoktu, bu yüzden
/// Policy Lite üzerinden devre dışı bırakılamıyordu) = 36 kural.
/// (QODR-0124 — Worker'ın kendi `RuleCatalog.cs`'i,
/// bu listeyi tamamen yerinden ettiğinden ve hiçbir üretim kod yolu
/// tarafından kullanılmadığından ölü kod olarak kaldırıldı.)
/// </summary>
public static class BuiltInRuleCatalog
{
    public static readonly IReadOnlyList<BuiltInRule> All =
    [
        // Architecture
        new("QD-DOTNET-ARCH-001", FindingCategory.Architecture, FindingSeverity.High, "Controller içinde business logic tespit edildi."),
        new("QD-DOTNET-ARCH-002", FindingCategory.Architecture, FindingSeverity.High, "Controller'dan Repository'ye doğrudan çağrı tespit edildi."),
        new("QD-DOTNET-ARCH-003", FindingCategory.Architecture, FindingSeverity.Medium, "Application katmanından Infrastructure concrete class bağımlılığı tespit edildi."),
        new("QD-DOTNET-ARCH-004", FindingCategory.Architecture, FindingSeverity.High, "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."),
        new("QD-DOTNET-ARCH-005", FindingCategory.Architecture, FindingSeverity.High, "Circular project reference tespit edildi."),

        // Security
        new("QD-DOTNET-SEC-001", FindingCategory.Security, FindingSeverity.Critical, "Hardcoded secret/token/password tespit edildi."),
        new("QD-DOTNET-SEC-002", FindingCategory.Security, FindingSeverity.High, "Public endpoint üzerinde auth attribute eksikliği tespit edildi."),
        new("QD-DOTNET-SEC-003", FindingCategory.Security, FindingSeverity.High, "Dangerous CORS policy tespit edildi."),
        new("QD-DOTNET-SEC-004", FindingCategory.Security, FindingSeverity.High, "Weak crypto/hash kullanımı tespit edildi."),
        new("QD-DOTNET-SEC-005", FindingCategory.Security, FindingSeverity.Critical, "SQL injection riski taşıyan dinamik sorgu birleştirme tespit edildi."),
        new("QD-DOTNET-SEC-006", FindingCategory.Security, FindingSeverity.High, "TLS sertifika doğrulaması devre dışı bırakılmış ya da eski TLS/SSL protokolü zorlanıyor."),
        new("QD-DOTNET-SEC-007", FindingCategory.Security, FindingSeverity.Medium, "Güvenlik değeri (token/parola/OTP/salt) kriptografik olmayan System.Random ile üretiliyor."),
        new("QD-DOTNET-SEC-008", FindingCategory.Security, FindingSeverity.High, "Razor/cshtml görünümünde kaçışsız HTML çıktısı (Html.Raw/MarkupString) tespit edildi — XSS riski."),

        // Config/Dependency
        new("QD-DOTNET-CONFIG-001", FindingCategory.ConfigDependency, FindingSeverity.High, "Plain text connection string appsettings/web.config içinde tespit edildi."),
        new("QD-DOTNET-CONFIG-002", FindingCategory.ConfigDependency, FindingSeverity.Medium, "Debug=true veya customErrors=Off gibi riskli config bayrakları tespit edildi."),
        new("QD-DOTNET-CONFIG-003", FindingCategory.ConfigDependency, FindingSeverity.Medium, "Secret olması gereken değerin config içine gömülü olduğu tespit edildi."),
        new("QD-DOTNET-CONFIG-004", FindingCategory.ConfigDependency, FindingSeverity.Low, "Yapılandırma dosyası ayrıştırılamadı; içerik güvenlik denetiminden geçirilemedi."),
        new("QD-DOTNET-CONFIG-005", FindingCategory.ConfigDependency, FindingSeverity.Low, "Üretim derlemesini zayıflatan MSBuild ayarı (Optimize=false / güvensiz BinaryFormatter) tespit edildi."),
        new("QD-DOTNET-DEP-001", FindingCategory.ConfigDependency, FindingSeverity.High, "Outdated NuGet package tespit edildi."),
        new("QD-DOTNET-DEP-002", FindingCategory.ConfigDependency, FindingSeverity.Critical, "Vulnerable NuGet package tespit edildi."),
        new("QD-DOTNET-DEP-003", FindingCategory.ConfigDependency, FindingSeverity.Critical, "OSV.dev canlı sorgusuna göre bilinen zafiyetli paket tespit edildi."),
        new("QD-DOTNET-DEP-004", FindingCategory.ConfigDependency, FindingSeverity.Medium, "Sabitlenmemiş (joker/açık uçlu) NuGet paket sürümü tespit edildi."),

        // Legacy
        new("QD-LEGACY-EOL-001", FindingCategory.Legacy, FindingSeverity.Critical, "Proje, desteği sona ermiş bir .NET Framework alt sürümünü hedefliyor."),
        new("QD-LEGACY-EOL-002", FindingCategory.Legacy, FindingSeverity.Medium, "Proje, desteği 12 ay içinde sona erecek bir .NET sürümünü hedefliyor."),
        new("QD-LEGACY-DEP-001", FindingCategory.Legacy, FindingSeverity.Medium, "packages.config kullanımı devam ediyor; PackageReference formatına geçilmemiş."),
        new("QD-LEGACY-PATTERN-001", FindingCategory.Legacy, FindingSeverity.Medium, "WCF endpoint tespit edildi; modern alternatif değerlendirmesi önerilir."),
        new("QD-LEGACY-PATTERN-002", FindingCategory.Legacy, FindingSeverity.High, "WebForms (.aspx) sayfa deseni tespit edildi; migration blocker olarak işaretlendi."),

        // Docker/CI (P1)
        new("QD-DOCKER-SEC-001", FindingCategory.DockerCi, FindingSeverity.High, "Dockerfile son stage'de USER direktifi tanımlı değil (root user kullanılıyor)."),
        new("QD-DOCKER-SEC-002", FindingCategory.DockerCi, FindingSeverity.Medium, "Dockerfile son stage'de HEALTHCHECK direktifi tanımlı değil."),
        new("QD-DOCKER-SEC-003", FindingCategory.DockerCi, FindingSeverity.Medium, "Güvensiz/etiketsiz base image kullanılıyor."),

        // Test (P1)
        new("QD-DOTNET-TEST-001", FindingCategory.Test, FindingSeverity.Medium, "Test projesi bulunamadı."),
        new("QD-DOTNET-TEST-002", FindingCategory.Test, FindingSeverity.Medium, "Public service için karşılık gelen test dosyası bulunamadı."),
        new("QD-DOTNET-TEST-003", FindingCategory.Test, FindingSeverity.Medium, "Integration test projesi bulunamadı (yalnızca unit test projeleri mevcut)."),
        new("QD-DOTNET-TEST-004", FindingCategory.Test, FindingSeverity.Medium, "CI pipeline'ında test çalıştırma adımı tespit edilemedi."),
        new("QD-DOTNET-TEST-005", FindingCategory.Test, FindingSeverity.Low, "Test coverage aracı (coverlet vb.) yapılandırılmamış."),

        // Maintainability (QODR-0121)
        new("QD-DOTNET-QUAL-001", FindingCategory.Maintainability, FindingSeverity.Medium, "Yüksek cyclomatic complexity tespit edildi."),
        new("QD-DOTNET-QUAL-002", FindingCategory.Maintainability, FindingSeverity.Medium, "Uzun method (long method) tespit edildi."),
        new("QD-DOTNET-QUAL-003", FindingCategory.Maintainability, FindingSeverity.High, "Tamamen boş catch bloğu tespit edildi."),
        new("QD-DOTNET-QUAL-004", FindingCategory.Maintainability, FindingSeverity.Medium, "Catch bloğu hatayı ne loglanıyor ne yeniden fırlatılıyor."),
        new("QD-DOTNET-QUAL-005", FindingCategory.Maintainability, FindingSeverity.Medium, "Blocking async çağrısı tespit edildi."),

        // CI/CD (QODR-0121)
        new("QD-CICD-001", FindingCategory.DockerCi, FindingSeverity.Medium, "CI pipeline'ında secret-scan adımı tespit edilemedi."),
        new("QD-CICD-002", FindingCategory.DockerCi, FindingSeverity.Medium, "CI pipeline'ında dependency-scan adımı tespit edilemedi."),
        new("QD-CICD-003", FindingCategory.DockerCi, FindingSeverity.Medium, "CI pipeline'ında tedarik zinciri riski (sabitlenmemiş action, write-all, curl|bash, pull_request_target + PR checkout) tespit edildi."),
    ];
}
