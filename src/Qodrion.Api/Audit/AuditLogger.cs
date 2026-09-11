using System.Text.Json;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Audit;

public class AuditLogger(QodrionDbContext db) : IAuditLogger
{
    public async Task LogAsync(Guid tenantId, string action, string entityType, string entityId, Guid? actorId, object? metadata = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata),
        });

        await db.SaveChangesAsync();
    }
}
