namespace Qodrion.Api.Audit;

public interface IAuditLogger
{
    Task LogAsync(Guid tenantId, string action, string entityType, string entityId, Guid? actorId, object? metadata = null);
}
