namespace Qodrion.Api.Data.Entities;

public class Tenant
{
    public Guid Id { get; set; }
    public required string Name { get; set; }

    /// <summary>MVP'de "local" sabittir; Faz 3+ multi-tenant SaaS için ayrım noktasıdır.</summary>
    public string Mode { get; set; } = "local";

    public ICollection<User> Users { get; set; } = new List<User>();
    public ICollection<Project> Projects { get; set; } = new List<Project>();
    public ICollection<PolicyPack> PolicyPacks { get; set; } = new List<PolicyPack>();
}
