using Qodrion.Worker.Analyzers;

namespace Qodrion.Worker.RuleCatalog;

/// <summary>
/// v6.1/v5.2.6.2 bölüm 8/9 — MVP P0 kural kataloğu (20 kural: Architecture 5,
/// Security 5, Config/Dependency 5, Legacy 5). Docker/CI ve Test kuralları
/// P1 analyzer'larla (QODR-0018/0019) birlikte eklenecektir.
/// </summary>
public static class RuleCatalog
{
    public static readonly IReadOnlyList<RuleDefinition> All =
    [
        // Architecture
        new("QD-DOTNET-ARCH-001", FindingCategory.Architecture, Severity.High, "Controller içinde business logic tespit edildi."),
        new("QD-DOTNET-ARCH-002", FindingCategory.Architecture, Severity.High, "Controller'dan Repository'ye doğrudan çağrı tespit edildi."),
        new("QD-DOTNET-ARCH-003", FindingCategory.Architecture, Severity.Medium, "Application katmanından Infrastructure concrete class bağımlılığı tespit edildi."),
        new("QD-DOTNET-ARCH-004", FindingCategory.Architecture, Severity.High, "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."),
        new("QD-DOTNET-ARCH-005", FindingCategory.Architecture, Severity.High, "Circular project reference tespit edildi."),

        // Security
        new("QD-DOTNET-SEC-001", FindingCategory.Security, Severity.Critical, "Hardcoded secret/token/password tespit edildi."),
        new("QD-DOTNET-SEC-002", FindingCategory.Security, Severity.High, "Public endpoint üzerinde auth attribute eksikliği tespit edildi."),
        new("QD-DOTNET-SEC-003", FindingCategory.Security, Severity.High, "Dangerous CORS policy tespit edildi."),
        new("QD-DOTNET-SEC-004", FindingCategory.Security, Severity.High, "Weak crypto/hash kullanımı tespit edildi."),
        new("QD-DOTNET-SEC-005", FindingCategory.Security, Severity.Critical, "SQL injection riski taşıyan dinamik sorgu birleştirme tespit edildi."),

        // Config/Dependency
        new("QD-DOTNET-CONFIG-001", FindingCategory.ConfigDependency, Severity.High, "Plain text connection string appsettings/web.config içinde tespit edildi."),
        new("QD-DOTNET-CONFIG-002", FindingCategory.ConfigDependency, Severity.Medium, "Debug=true veya customErrors=Off gibi riskli config bayrakları tespit edildi."),
        new("QD-DOTNET-CONFIG-003", FindingCategory.ConfigDependency, Severity.Medium, "Secret olması gereken değerin config içine gömülü olduğu tespit edildi."),
        new("QD-DOTNET-DEP-001", FindingCategory.ConfigDependency, Severity.High, "Outdated NuGet package tespit edildi."),
        new("QD-DOTNET-DEP-002", FindingCategory.ConfigDependency, Severity.Critical, "Vulnerable NuGet package tespit edildi."),

        // Legacy
        new("QD-LEGACY-EOL-001", FindingCategory.Legacy, Severity.Critical, "Proje, desteği sona ermiş bir .NET Framework alt sürümünü hedefliyor."),
        new("QD-LEGACY-EOL-002", FindingCategory.Legacy, Severity.Medium, "Proje, desteği 12 ay içinde sona erecek bir .NET sürümünü hedefliyor."),
        new("QD-LEGACY-DEP-001", FindingCategory.Legacy, Severity.Medium, "packages.config kullanımı devam ediyor; PackageReference formatına geçilmemiş."),
        new("QD-LEGACY-PATTERN-001", FindingCategory.Legacy, Severity.Medium, "WCF endpoint tespit edildi; modern alternatif değerlendirmesi önerilir."),
        new("QD-LEGACY-PATTERN-002", FindingCategory.Legacy, Severity.High, "WebForms (.aspx) sayfa deseni tespit edildi; migration blocker olarak işaretlendi."),
    ];

    public static RuleDefinition? Get(string ruleId) => All.FirstOrDefault(r => r.RuleId == ruleId);
}
