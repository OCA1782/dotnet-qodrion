using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Governance;
using Qodrion.Api.Messaging;

namespace Qodrion.Api.Remediation;

/// <summary>
/// v6.1 bölüm 11 — "Kontrollü remediation": Plan → Approve/Reject →
/// Dry-run aşamaları. Dry-run sonucu tüketimi `RemediationResultConsumer`
/// ve `PatchRun` görüntüleme `PatchRunEndpoints`'tedir.
/// </summary>
public static class RemediationPlanEndpoints
{
    public static void MapRemediationPlanEndpoints(this WebApplication app)
    {
        // QODR-0097 — daha önce bulunan finding'lerin ÇAĞIRANIN
        // tenant'ına ait olup olmadığı kontrol edilmiyordu: başka bir
        // tenant'ın bulgusu, bu tenant'ın remediation planına "adopte
        // edilebiliyordu".
        app.MapPost("/api/remediation-plans", async (
            CreateRemediationPlanRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            // QODR-0159 — gövde `{}` iken FindingIds null gelir; önceden NullReferenceException (500) atıyordu.
            if (request.FindingIds is null || request.FindingIds.Count == 0)
            {
                return Results.BadRequest(new { message = "At least one finding is required." });
            }

            if (request.RequiredApprovalCount is { } requiredApprovalCount && (requiredApprovalCount < 1 || requiredApprovalCount > 10))
            {
                return Results.BadRequest(new { message = "RequiredApprovalCount 1-10 aralığında olmalıdır." });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var findings = await db.Findings
                .Include(f => f.ScanRun)
                .ThenInclude(s => s!.Project)
                .Where(f => request.FindingIds.Contains(f.Id))
                .ToListAsync();
            if (findings.Count != request.FindingIds.Distinct().Count()
                || findings.Any(f => f.ScanRun?.Project?.TenantId != tenantId))
            {
                return Results.NotFound(new { message = "One or more findings were not found." });
            }

            var ineligibleRuleIds = findings
                .Where(f => !RemediationRuleCatalog.IsRemediationAllowed(f.RuleId))
                .Select(f => f.RuleId)
                .Distinct()
                .ToList();
            if (ineligibleRuleIds.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = $"The following rules are not eligible for automated remediation: {string.Join(", ", ineligibleRuleIds)}",
                });
            }

            var plan = new RemediationPlan
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                FindingIdsJson = JsonSerializer.Serialize(request.FindingIds),
                Strategy = string.IsNullOrWhiteSpace(request.Strategy) ? "AutoTemplate" : request.Strategy,
                RequiredApprovalCount = request.RequiredApprovalCount ?? 1,
            };

            db.RemediationPlans.Add(plan);
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "RemediationPlanCreated", nameof(RemediationPlan), plan.Id.ToString(),
                principal.GetUserId(), metadata: new { request.FindingIds, plan.Strategy });

            return Results.Created($"/api/remediation-plans/{plan.Id}", await ToResponseAsync(plan, db));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapGet("/api/remediation-plans/{id:guid}", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var plan = await db.RemediationPlans.FindAsync(id);
            if (plan is null || plan.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(await ToResponseAsync(plan, db));
        }).RequireAuthorization();

        // QODR-0097 — daha önce tenant kontrolü yoktu (plan zaten kendi
        // TenantId'sine sahip, ama hiç karşılaştırılmıyordu).
        app.MapPost("/api/remediation-plans/{id:guid}/approve", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var plan = await db.RemediationPlans.FindAsync(id);
            if (plan is null || plan.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (plan.Status != RemediationPlanStatus.PendingApproval)
            {
                return Results.Conflict(new { message = $"Plan is not pending approval (status: {plan.Status})." });
            }

            var actorId = principal.GetUserId();

            // QODR-0116 — "N-of-M": onay her zaman kaydedilir; eşik henüz
            // karşılanmadıysa plan `PendingApproval` kalır.
            var approvedCount = await GovernanceApprovalHelper.RecordApprovalAsync(
                db, plan.TenantId, GovernanceEntityType.RemediationPlan, plan.Id, actorId, cancellationToken);
            if (approvedCount is null)
            {
                return Results.Conflict(new { message = "You have already approved this plan." });
            }

            if (approvedCount < plan.RequiredApprovalCount)
            {
                await audit.LogAsync(plan.TenantId, "RemediationApprovalRecorded", nameof(RemediationPlan), plan.Id.ToString(), actorId,
                    metadata: new { ApprovedCount = approvedCount, plan.RequiredApprovalCount });

                return Results.Ok(await ToResponseAsync(plan, db));
            }

            plan.Status = RemediationPlanStatus.Approved;
            plan.ApprovedByUserId = actorId;
            plan.ApprovedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(plan.TenantId, "RemediationApproved", nameof(RemediationPlan), plan.Id.ToString(), actorId);

            return Results.Ok(await ToResponseAsync(plan, db));
        }).RequireAuthorization(Policies.ApproverOnly);

        // QODR-0097 — daha önce tenant kontrolü yoktu.
        app.MapPost("/api/remediation-plans/{id:guid}/reject", async (
            Guid id, RejectRemediationPlanRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var plan = await db.RemediationPlans.FindAsync(id);
            if (plan is null || plan.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (plan.Status != RemediationPlanStatus.PendingApproval)
            {
                return Results.Conflict(new { message = $"Plan is not pending approval (status: {plan.Status})." });
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Results.BadRequest(new { message = "Reason is required to reject a plan." });
            }

            plan.Status = RemediationPlanStatus.Rejected;
            plan.RejectionReason = request.Reason;
            await db.SaveChangesAsync();

            await audit.LogAsync(plan.TenantId, "RemediationRejected", nameof(RemediationPlan), plan.Id.ToString(),
                principal.GetUserId(), metadata: new { request.Reason });

            return Results.Ok(await ToResponseAsync(plan, db));
        }).RequireAuthorization(Policies.ApproverOnly);

        // Araç commit/push yapmaz: değişikliği geliştirici kendi deposunda uygular. Bu uç, uygulandığını (commit/dal/not)
        // kim ve ne zaman bildirdiğiyle audit log'a işler. Bulguları Fixed yapmaz; onu sonraki tarama doğrular.
        app.MapPost("/api/remediation-plans/{id:guid}/mark-applied", async (
            Guid id, MarkRemediationAppliedRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var plan = await db.RemediationPlans.FindAsync(id);
            if (plan is null || plan.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (plan.Status != RemediationPlanStatus.Approved)
            {
                return Results.Conflict(new { message = $"Plan is not approved (status: {plan.Status})." });
            }

            if (plan.AppliedAtUtc is not null)
            {
                return Results.Conflict(new { message = "Bu plan için uygulama zaten bildirilmiş." });
            }

            if (string.IsNullOrWhiteSpace(request.CommitRef))
            {
                return Results.BadRequest(new { message = "Commit/değişiklik referansı zorunludur." });
            }

            var actorId = principal.GetUserId();
            plan.AppliedByUserId = actorId;
            plan.AppliedAtUtc = DateTime.UtcNow;
            plan.AppliedCommitRef = request.CommitRef.Trim();
            plan.AppliedBranch = string.IsNullOrWhiteSpace(request.Branch) ? null : request.Branch.Trim();
            plan.AppliedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            await db.SaveChangesAsync();

            await audit.LogAsync(plan.TenantId, "RemediationAppliedByDeveloper", nameof(RemediationPlan), plan.Id.ToString(), actorId,
                metadata: new { plan.AppliedCommitRef, plan.AppliedBranch, plan.AppliedNote, FindingCount = (JsonSerializer.Deserialize<List<Guid>>(plan.FindingIdsJson) ?? []).Count });

            return Results.Ok(await ToResponseAsync(plan, db));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0097 — daha önce tenant kontrolü yoktu.
        app.MapPost("/api/remediation-plans/{id:guid}/dry-run", async (
            Guid id, TriggerDryRunRequest request, QodrionDbContext db, IAuditLogger audit,
            IRemediationDryRunPublisher publisher, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var plan = await db.RemediationPlans.FindAsync(id);
            if (plan is null || plan.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (plan.Status != RemediationPlanStatus.Approved)
            {
                return Results.Conflict(new { message = $"Plan is not approved (status: {plan.Status})." });
            }

            var findingIds = JsonSerializer.Deserialize<List<Guid>>(plan.FindingIdsJson) ?? [];
            var findings = await db.Findings.Where(f => findingIds.Contains(f.Id)).ToListAsync();

            var patchRun = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id };
            db.PatchRuns.Add(patchRun);
            await db.SaveChangesAsync();

            await audit.LogAsync(plan.TenantId, "DryRunStarted", nameof(PatchRun), patchRun.Id.ToString(), principal.GetUserId());

            var findingInfos = findings
                .Select(f => new RemediationFindingInfo(
                    f.Id, f.RuleId, RemediationRuleCatalog.GetTemplateKey(f.RuleId)!, f.FilePath, f.LineStart, f.LineEnd))
                .ToList();

            await publisher.PublishAsync(new RemediationDryRunRequested(patchRun.Id, request.Path, findingInfos));

            return Results.Created($"/api/patch-runs/{patchRun.Id}", await PatchRunEndpoints.ToResponseAsync(patchRun));
        }).RequireAuthorization(Policies.AdminOrReviewer);
    }

    private static async Task<RemediationPlanResponse> ToResponseAsync(RemediationPlan plan, QodrionDbContext db)
    {
        var approvedCount = await GovernanceApprovalHelper.GetApprovedCountAsync(
            db, GovernanceEntityType.RemediationPlan, plan.Id, CancellationToken.None);

        return new(
            plan.Id,
            JsonSerializer.Deserialize<List<Guid>>(plan.FindingIdsJson) ?? [],
            plan.Strategy,
            plan.Status.ToString(),
            plan.RejectionReason,
            plan.ApprovedByUserId,
            plan.ApprovedAtUtc,
            plan.CreatedAtUtc,
            approvedCount,
            plan.RequiredApprovalCount,
            plan.AppliedByUserId,
            plan.AppliedAtUtc,
            plan.AppliedCommitRef,
            plan.AppliedBranch,
            plan.AppliedNote);
    }
}
