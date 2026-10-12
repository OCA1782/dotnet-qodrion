namespace Qodrion.Api.Data.Entities;

public class Project
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Name { get; set; }

    /// <summary>Gerçek dosya sistemi yolu DB'ye açık yazılmaz; yalnızca hash tutulur. Git-kaynaklı projelerde null.</summary>
    public string? LocalPathHash { get; set; }

    /// <summary>QODR-0151 — SHA256(ham repo URL'si — TOKEN YOK). Local-kaynaklı projelerde null.</summary>
    public string? GitRepoUrlHash { get; set; }

    /// <summary>Yalnızca görüntüleme amaçlı (ör. "Git" rozeti). Local-kaynaklı projelerde null.</summary>
    public GitProviderKind? GitProvider { get; set; }

    /// <summary>Nullable FK — credential sonradan silinirse SetNull (proje Git-kaynaklı olduğunu kaybetmez, yalnızca hangi credential'ı kullandığını).</summary>
    public Guid? GitCredentialId { get; set; }

    public ProjectDomain Domain { get; set; } = ProjectDomain.Other;
    public ProjectCriticality Criticality { get; set; } = ProjectCriticality.Normal;

    /// <summary>QODR-0152 — "Pasif Et" (Users) deseninin Projects karşılığı: asla hard-delete, yalnızca arşivle.</summary>
    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    /// <summary>ProjectFingerprintJob tarafından doldurulur; import anında null'dur.</summary>
    public string? TechStackJson { get; set; }

    /// <summary>JSON string dizisi (ör. ["bin","obj",".git"]). Analyzer/fingerprint tarama kapsamını daraltır.</summary>
    public string? IgnoreRulesJson { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ScanRun> ScanRuns { get; set; } = new List<ScanRun>();
}
