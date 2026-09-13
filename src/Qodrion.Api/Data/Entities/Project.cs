namespace Qodrion.Api.Data.Entities;

public class Project
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Name { get; set; }

    /// <summary>Gerçek dosya sistemi yolu DB'ye açık yazılmaz; yalnızca hash tutulur.</summary>
    public required string LocalPathHash { get; set; }

    public ProjectDomain Domain { get; set; } = ProjectDomain.Other;
    public ProjectCriticality Criticality { get; set; } = ProjectCriticality.Normal;

    /// <summary>ProjectFingerprintJob tarafından doldurulur; import anında null'dur.</summary>
    public string? TechStackJson { get; set; }

    /// <summary>JSON string dizisi (ör. ["bin","obj",".git"]). Analyzer/fingerprint tarama kapsamını daraltır.</summary>
    public string? IgnoreRulesJson { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ScanRun> ScanRuns { get; set; } = new List<ScanRun>();
}
