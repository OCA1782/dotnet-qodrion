using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;

namespace Qodrion.Api.Scans;

public static class ScanEndpoints
{
    public static void MapScanEndpoints(this WebApplication app)
    {
        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // authenticated Admin/Reviewer başka bir tenant'ın projesi için
        // scan başlatabiliyordu.
        app.MapPost("/api/projects/{projectId:guid}/scans", async (
            Guid projectId, StartScanRequest request, QodrionDbContext db, IScanRequestPublisher publisher, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(projectId);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (string.IsNullOrWhiteSpace(request.Path))
            {
                return Results.BadRequest(new { message = "Path is required." });
            }

            if (!Directory.Exists(request.Path))
            {
                return Results.BadRequest(new { message = "Path not found or inaccessible." });
            }

            var scanRun = new ScanRun
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                Status = ScanStatus.Queued,
                Profile = "Full",
            };

            db.ScanRuns.Add(scanRun);
            await db.SaveChangesAsync();

            var ignoreRules = project.IgnoreRulesJson is not null
                ? JsonSerializer.Deserialize<string[]>(project.IgnoreRulesJson) ?? []
                : [];

            // Gerçek path yalnızca burada, kuyruk mesajında taşınır; DB'ye asla yazılmaz.
            await publisher.PublishAsync(new ScanRequested(scanRun.Id, project.Id, request.Path, ignoreRules));

            return Results.Created($"/api/scans/{scanRun.Id}", ToResponse(scanRun));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0096 — çağıranın tenant'ına ait olmayan bir scan için de
        // kayıt var olsa bile 404 döner (403 değil, var olup olmadığını
        // sızdırmamak için).
        app.MapGet("/api/scans/{scanId:guid}", async (Guid scanId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var scanRun = await db.ScanRuns.FindAsync(scanId);
            if (scanRun is null || await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(ToResponse(scanRun));
        }).RequireAuthorization();

        // QODR-0062 — Web Console Dashboard'ın "son scan durumu" sütunu
        // için eklendi (bkz. GET /api/scans/{scanId}/reports deseniyle
        // tutarlı, bir kaynağın alt-koleksiyonu).
        app.MapGet("/api/projects/{projectId:guid}/scans", async (Guid projectId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(projectId);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var scanRuns = await db.ScanRuns
                .Where(s => s.ProjectId == projectId)
                .OrderByDescending(s => s.CreatedAtUtc)
                .ToListAsync();

            return Results.Ok(scanRuns.Select(ToResponse));
        }).RequireAuthorization();
    }

    private static ScanRunResponse ToResponse(ScanRun scanRun) => new(
        scanRun.Id,
        scanRun.ProjectId,
        scanRun.Status.ToString(),
        scanRun.Profile,
        scanRun.StartedAtUtc,
        scanRun.FinishedAtUtc,
        scanRun.ScoreSummaryJson,
        scanRun.CreatedAtUtc);
}
