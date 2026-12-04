using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Findings;

public static class FindingEndpoints
{
    public static void MapFindingEndpoints(this WebApplication app)
    {
        app.MapGet("/api/scans/{scanId:guid}/findings", async (
            Guid scanId,
            QodrionDbContext db,
            ClaimsPrincipal principal,
            string? severity,
            string? category,
            string? status,
            int skip = 0,
            int take = 50) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            var query = db.Findings.Where(f => f.ScanRunId == scanId);

            if (!string.IsNullOrWhiteSpace(severity))
            {
                if (!Enum.TryParse<FindingSeverity>(severity, ignoreCase: true, out var severityValue))
                {
                    return Results.BadRequest(new { message = $"Invalid severity: {severity}" });
                }
                query = query.Where(f => f.Severity == severityValue);
            }

            if (!string.IsNullOrWhiteSpace(category))
            {
                if (!Enum.TryParse<FindingCategory>(category, ignoreCase: true, out var categoryValue))
                {
                    return Results.BadRequest(new { message = $"Invalid category: {category}" });
                }
                query = query.Where(f => f.Category == categoryValue);
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<FindingLifecycleStatus>(status, ignoreCase: true, out var statusValue))
                {
                    return Results.BadRequest(new { message = $"Invalid status: {status}" });
                }
                query = query.Where(f => f.LifecycleStatus == statusValue);
            }

            var findings = await query
                .OrderByDescending(f => f.CreatedAtUtc)
                .Skip(Math.Max(skip, 0))
                .Take(Math.Clamp(take, 1, 200))
                .ToListAsync();

            return Results.Ok(findings.Select(ToResponse));
        }).RequireAuthorization();

        app.MapGet("/api/scans/{scanId:guid}/findings/heatmap", async (Guid scanId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            var cells = await db.Findings
                .Where(f => f.ScanRunId == scanId)
                .GroupBy(f => new { f.Category, f.Severity })
                .Select(g => new FindingsHeatmapCell(g.Key.Category.ToString(), g.Key.Severity.ToString(), g.Count()))
                .ToListAsync();

            return Results.Ok(cells);
        }).RequireAuthorization();

        app.MapGet("/api/findings/{findingId:guid}", async (Guid findingId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var finding = await db.Findings.Include(f => f.Evidence).FirstOrDefaultAsync(f => f.Id == findingId);
            if (finding is null || await TenantOwnership.FindingTenantIdAsync(db, findingId) != tenantId)
            {
                return Results.NotFound();
            }

            // QODR-0171 — detayda kanıt, ayrı FindingEvidence tablosundan okunur (eski kayıtlar için migration geri doldurur).
            return Results.Ok(ToResponse(finding) with
            {
                Evidence = finding.Evidence
                    .OrderBy(e => e.CreatedAtUtc)
                    .Select(e => new FindingEvidenceResponse(e.Id, e.EvidenceType, e.Location, e.SnippetHash, e.RedactedSnippet))
                    .ToList(),
            });
        }).RequireAuthorization().Produces<FindingResponse>();

        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // Admin/Reviewer/Approver başka bir tenant'ın bulgusunun lifecycle
        // status'unu değiştirebiliyordu (ör. Suppressed/AcceptedRisk'e
        // çekebiliyordu).
        app.MapPatch("/api/findings/{findingId:guid}/status", async (
            Guid findingId,
            UpdateFindingStatusRequest request,
            QodrionDbContext db,
            IAuditLogger audit,
            Microsoft.Extensions.Options.IOptions<GovernanceOptions> governance,
            ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var finding = await db.Findings
                .Include(f => f.ScanRun)
                .ThenInclude(s => s!.Project)
                .FirstOrDefaultAsync(f => f.Id == findingId);
            if (finding is null || finding.ScanRun?.Project?.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (!Enum.TryParse<FindingLifecycleStatus>(request.Status, ignoreCase: true, out var newStatus))
            {
                return Results.BadRequest(new { message = $"Invalid status: {request.Status}" });
            }

            // v6.1 §4: accepted risk / suppression yalnızca Approver rolünün yetkisidir (Admin değil).
            var isApprover = principal.IsInRole(nameof(UserRole.Approver));

            switch (newStatus)
            {
                case FindingLifecycleStatus.InReview:
                    if (finding.LifecycleStatus != FindingLifecycleStatus.Open)
                    {
                        return Results.BadRequest(new { message = "Only Open findings can move to InReview." });
                    }
                    break;

                case FindingLifecycleStatus.AcceptedRisk:
                    if (finding.LifecycleStatus != FindingLifecycleStatus.InReview)
                    {
                        return Results.BadRequest(new { message = "Only InReview findings can move to AcceptedRisk." });
                    }
                    if (!isApprover)
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }
                    if (string.IsNullOrWhiteSpace(request.Reason) || request.ExpiresAt is null)
                    {
                        return Results.BadRequest(new { message = "Reason and expiresAt are required for AcceptedRisk." });
                    }
                    // QODR-0174 — v6.1: "Süreli risk kabulü zorunludur". Eskiden süre ZORUNLU ama sınırsızdı (geçmiş tarih
                    // ya da 10 yıl sonrası kabul ediliyordu); artık gelecekte ve azami süre (varsayılan 90 gün) içinde olmalı.
                    if (governance.Value.ValidateExpiry(request.ExpiresAt, DateTime.UtcNow, "Accepted risk") is { } acceptedRiskError)
                    {
                        return Results.BadRequest(new { message = acceptedRiskError });
                    }
                    break;

                case FindingLifecycleStatus.Suppressed:
                    if (finding.LifecycleStatus != FindingLifecycleStatus.InReview)
                    {
                        return Results.BadRequest(new { message = "Only InReview findings can be Suppressed." });
                    }
                    if (!isApprover)
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }
                    if (string.IsNullOrWhiteSpace(request.Reason) || request.ExpiresAt is null)
                    {
                        return Results.BadRequest(new { message = "Reason and expiresAt are required for Suppressed." });
                    }
                    if (governance.Value.ValidateExpiry(request.ExpiresAt, DateTime.UtcNow, "Suppression") is { } suppressionError)
                    {
                        return Results.BadRequest(new { message = suppressionError });
                    }
                    break;

                case FindingLifecycleStatus.FalsePositive:
                    // v6.1: herhangi bir durumdan FalsePositive'e geçilebilir.
                    break;

                default:
                    return Results.BadRequest(new { message = $"Status {newStatus} cannot be set directly via this endpoint." });
            }

            var previousStatus = finding.LifecycleStatus;
            finding.LifecycleStatus = newStatus;

            if (newStatus is FindingLifecycleStatus.AcceptedRisk or FindingLifecycleStatus.Suppressed)
            {
                db.Suppressions.Add(new Suppression
                {
                    Id = Guid.NewGuid(),
                    FindingId = finding.Id,
                    Reason = request.Reason!,
                    ExpiresAt = request.ExpiresAt!.Value,
                    ApproverId = principal.GetUserId() ?? Guid.Empty,
                });
            }

            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "FindingStatusChanged", nameof(Finding), finding.Id.ToString(),
                principal.GetUserId(), metadata: new { From = previousStatus.ToString(), To = newStatus.ToString(), request.Reason, request.ExpiresAt }); // QODR-0174: risk kabulü/suppression bitişi audit'te görünür

            return Results.Ok(ToResponse(finding));
        }).RequireAuthorization(Policies.AdminOrReviewerOrApprover);

        // QODR-0106 — `GET /api/users` (atanabilecek kullanıcı listesini
        // çekmek için gerekli) zaten AdminOnly; bu uç da tutarlı olarak
        // Admin'e açık.
        app.MapPatch("/api/findings/{findingId:guid}/assignee", async (
            Guid findingId,
            UpdateFindingAssigneeRequest request,
            QodrionDbContext db,
            IAuditLogger audit,
            ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var finding = await db.Findings.FindAsync(findingId);
            if (finding is null || await TenantOwnership.FindingTenantIdAsync(db, findingId) != tenantId)
            {
                return Results.NotFound();
            }

            if (request.UserId is { } userId && !await db.Users.AnyAsync(u => u.Id == userId && u.TenantId == tenantId))
            {
                return Results.BadRequest(new { message = "User not found in this tenant." });
            }

            var previousAssignee = finding.AssignedToUserId;
            finding.AssignedToUserId = request.UserId;
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "FindingAssigneeChanged", nameof(Finding), finding.Id.ToString(),
                principal.GetUserId(), metadata: new { From = previousAssignee, To = request.UserId });

            return Results.Ok(ToResponse(finding));
        }).RequireAuthorization(Policies.AdminOnly);
    }

    private static FindingResponse ToResponse(Finding f) => new(
        f.Id,
        f.ScanRunId,
        f.RuleId,
        f.Title,
        f.Category.ToString(),
        f.Severity.ToString(),
        f.Confidence.ToString(),
        f.FilePath,
        f.LineStart,
        f.LineEnd,
        f.EvidenceType,
        f.EvidenceHash,
        f.AnalyzerName,
        f.AnalyzerVersion,
        f.RemediationHint,
        f.LifecycleStatus.ToString(),
        f.CreatedAtUtc,
        f.AssignedToUserId);
}
