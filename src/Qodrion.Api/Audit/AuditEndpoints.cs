using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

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
            Guid? projectId,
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

            // QODR-0101 — EntityType'ların yalnızca "Project" ve "Finding"
            // olanları bir projeye net şekilde bağlanabiliyor (bkz. task
            // dosyasındaki kapsam notu); diğerleri (User, RemediationPlan/
            // PatchRun, Policy*) tenant-seviyesinde olduğu için proje
            // filtresi aktifken doğal olarak listeden çıkar.
            if (projectId.HasValue)
            {
                var projectIdText = projectId.Value.ToString();
                var findingIdsForProject = await db.Findings
                    .Where(f => f.ScanRun!.ProjectId == projectId.Value)
                    .Select(f => f.Id.ToString())
                    .ToListAsync();

                query = query.Where(a =>
                    (a.EntityType == nameof(Project) && a.EntityId == projectIdText) ||
                    (a.EntityType == nameof(Finding) && findingIdsForProject.Contains(a.EntityId)));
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
