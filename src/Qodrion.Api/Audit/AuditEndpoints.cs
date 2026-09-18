using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;

namespace Qodrion.Api.Audit;

public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this WebApplication app)
    {
        // QODR-0098 — daha önce tenant kontrolü yoktu: herhangi bir
        // Admin/Approver tüm tenant'ların denetim kaydını görebiliyordu.
        app.MapGet("/api/audit-logs", async (
            QodrionDbContext db,
            ClaimsPrincipal principal,
            Guid? actorId,
            string? action,
            string? entityType,
            DateTime? from,
            DateTime? to,
            int skip = 0,
            int take = 50) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var query = db.AuditLogs.Where(a => a.TenantId == tenantId);

            if (actorId.HasValue)
            {
                query = query.Where(a => a.ActorId == actorId);
            }

            if (!string.IsNullOrWhiteSpace(action))
            {
                query = query.Where(a => a.Action == action);
            }

            if (!string.IsNullOrWhiteSpace(entityType))
            {
                query = query.Where(a => a.EntityType == entityType);
            }

            if (from.HasValue)
            {
                query = query.Where(a => a.TimestampUtc >= from.Value);
            }

            if (to.HasValue)
            {
                query = query.Where(a => a.TimestampUtc <= to.Value);
            }

            var results = await query
                .OrderByDescending(a => a.TimestampUtc)
                .Skip(Math.Max(skip, 0))
                .Take(Math.Clamp(take, 1, 200))
                .Select(a => new AuditLogResponse(a.Id, a.ActorId, a.Action, a.EntityType, a.EntityId, a.MetadataJson, a.TimestampUtc))
                .ToListAsync();

            return Results.Ok(results);
        }).RequireAuthorization(Policies.AdminOrApprover);
    }
}
