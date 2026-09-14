namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 10/13 — MVP'de yalnızca built-in bir pack vardır (tenant
/// başına tek aktif pack). Custom YAML pack'ler Faz 2 kapsamındadır;
/// `ContentYaml` alanı şema uyumluluğu için burada durur ama MVP'de
/// kullanılmaz.
/// </summary>
public class PolicyPack
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Name { get; set; }
    public required string Version { get; set; }
    public string? ContentYaml { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<PolicyRule> Rules { get; set; } = new List<PolicyRule>();
}
