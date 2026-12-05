using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Remediation;

/// <summary>
/// PatchRun görüntüleme uçları — dry-run tetikleme
/// `RemediationPlanEndpoints`'tedir (bkz. `dry-run` uç noktası).
/// </summary>
public static class PatchRunEndpoints
{
    public static void MapPatchRunEndpoints(this WebApplication app)
    {
        app.MapGet("/api/patch-runs/{id:guid}", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var patchRun = await db.PatchRuns.FindAsync(id);
            if (patchRun is null || await TenantOwnership.PatchRunTenantIdAsync(db, id) != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(await ToResponseAsync(patchRun));
        }).RequireAuthorization();

        // QODR-0172 — v6.1 §12 "Rollback": otomatik auto-revert YOK; kullanıcı `git apply -R` veya local branch silme ile manuel döner.
        // Rehber kullanıcıya GÖSTERİLDİĞİNDE `RollbackGuidanceShown` audit olayı yazılır (hiçbir yerde yazılmıyordu).
        app.MapPost("/api/patch-runs/{id:guid}/rollback-guidance", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var patchRun = await db.PatchRuns.FindAsync(id);
            if (patchRun is null || await TenantOwnership.PatchRunTenantIdAsync(db, id) != tenantId)
            {
                return Results.NotFound();
            }

            // Geri alınacak bir şey ancak üretilmiş bir diff varsa anlamlıdır.
            if (patchRun.Status != PatchRunStatus.DryRunSucceeded || patchRun.DiffRef is null)
            {
                return Results.Conflict(new { message = "Geri alma rehberi yalnızca başarılı bir dry-run (diff üretilmiş) için gösterilir." });
            }

            await audit.LogAsync(tenantId, "RollbackGuidanceShown", nameof(PatchRun), patchRun.Id.ToString(),
                principal.GetUserId(), metadata: new { patchRun.RemediationPlanId });

            return Results.Ok(RollbackGuidance.For(patchRun.Id));
        }).RequireAuthorization().Produces<RollbackGuidanceResponse>();

        app.MapGet("/api/remediation-plans/{id:guid}/validation-result", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.RemediationPlanTenantIdAsync(db, id) != tenantId)
            {
                return Results.NotFound();
            }

            var latestPatchRun = await db.PatchRuns
                .Where(p => p.RemediationPlanId == id)
                .OrderByDescending(p => p.CreatedAtUtc)
                .FirstOrDefaultAsync();

            if (latestPatchRun is null)
            {
                return Results.NotFound(new { message = "No dry-run has been triggered for this plan yet." });
            }

            return Results.Ok(await ToResponseAsync(latestPatchRun));
        }).RequireAuthorization();
    }

    public static async Task<PatchRunResponse> ToResponseAsync(PatchRun p)
    {
        string? diffText = null;
        if (p.DiffRef is not null && File.Exists(p.DiffRef))
        {
            diffText = await File.ReadAllTextAsync(p.DiffRef);
        }

        return new PatchRunResponse(p.Id, p.RemediationPlanId, p.Status.ToString(), diffText, p.ValidationDiagnostics, p.CreatedAtUtc, p.CompletedAtUtc, p.BuildOutcome, p.BranchSuggestion);
    }
}
