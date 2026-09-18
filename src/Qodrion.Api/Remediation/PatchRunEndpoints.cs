using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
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

        return new PatchRunResponse(p.Id, p.RemediationPlanId, p.Status.ToString(), diffText, p.ValidationDiagnostics, p.CreatedAtUtc, p.CompletedAtUtc);
    }
}
