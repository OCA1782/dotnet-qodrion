namespace Qodrion.Api.Audit;

public record AuditLogResponse(
    Guid Id,
    Guid? ActorId,
    string Action,
    string EntityType,
    string EntityId,
    string? MetadataJson,
    DateTime TimestampUtc);
