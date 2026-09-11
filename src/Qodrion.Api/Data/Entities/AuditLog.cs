namespace Qodrion.Api.Data.Entities;

/// <summary>Append-only kayıt; QodrionDbContext.SaveChangesAsync bunu zorunlu kılar.</summary>
public class AuditLog
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>Self-bootstrap aksiyonlarda (first-admin-setup) null olabilir.</summary>
    public Guid? ActorId { get; set; }

    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public required string EntityId { get; set; }

    public string? MetadataJson { get; set; }

    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
