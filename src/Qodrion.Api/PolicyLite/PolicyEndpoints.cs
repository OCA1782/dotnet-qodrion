using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Governance;

namespace Qodrion.Api.PolicyLite;

/// <summary>
/// v6.1 bölüm 10 — "Policy version görüntüleme: Var" ve "Rule
/// enable/disable: Sınırlı, yalnızca Admin." Dokümanda bu endpoint'ler
/// tanımlı değildi; bu görevde (QODR-0038) sıfırdan tasarlandı.
/// QODR-0076'da (Web Console UI) `GET /api/policies/active` ve
/// `GET /api/policies/packs`, Reviewer'ın bir değişiklik önermesi/
/// Approver'ın bir öneriyi değerlendirmesi için gerekli bağlamı
/// (hangi kural/pack var) görebilmesi amacıyla `AdminOrReviewerOrApprover`'a
/// gevşetildi — tüm mutasyon endpoint'leri (`PATCH .../rules/{ruleId}`,
/// `POST .../packs`, `POST .../packs/{id}/activate`) Admin-only kalır.
/// </summary>
public static class PolicyEndpoints
{
    public static void MapPolicyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/policies/active", async (QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var pack = await GetActivePackAsync(db, tenantId, cancellationToken);
            if (pack is null)
            {
                return Results.NotFound(new { message = "No active policy pack found." });
            }

            var rules = pack.Rules.OrderBy(r => r.RuleId).Select(ToResponse).ToList();
            return Results.Ok(new ActivePolicyResponse(pack.Id, pack.Name, pack.Version, rules));
        }).RequireAuthorization(Policies.AdminOrReviewerOrApprover);

        app.MapPatch("/api/policies/rules/{ruleId}", async (
            string ruleId,
            UpdatePolicyRuleRequest request,
            QodrionDbContext db,
            IAuditLogger audit,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var pack = await GetActivePackAsync(db, tenantId, cancellationToken);
            if (pack is null)
            {
                return Results.NotFound(new { message = "No active policy pack found." });
            }

            var rule = pack.Rules.FirstOrDefault(r => r.RuleId == ruleId);
            if (rule is null)
            {
                return Results.NotFound();
            }

            if (!request.IsEnabled && string.IsNullOrWhiteSpace(request.Reason))
            {
                return Results.BadRequest(new { message = "Reason is required to disable a rule." });
            }

            var actorId = principal.GetUserId();

            ApplyRuleToggle(rule, request.IsEnabled, request.Reason, actorId);

            await db.SaveChangesAsync(cancellationToken);

            var action = request.IsEnabled ? "PolicyRuleEnabled" : "PolicyRuleDisabled";
            await audit.LogAsync(pack.TenantId, action, nameof(PolicyRule), rule.Id.ToString(), actorId,
                metadata: new { rule.RuleId, request.Reason });

            return Results.Ok(ToResponse(rule));
        }).RequireAuthorization(Policies.AdminOnly);

        // QODR-0074 — v6.1 bölüm 10 "kuruma özel pack varyantları" +
        // "custom YAML editor" + "policy import/export". Sprint 5'te tenant
        // başına yalnızca tek, built-in bir pack seed ediliyordu; bu üç
        // endpoint tenant başına çoklu pack'i, YAML import/export'u ve
        // birini aktive etmeyi ekler. Onay akışı (öner/onayla) kasıtlı
        // olarak bu görevin kapsamı dışıdır (bkz. QODR-0075) — buradaki
        // aksiyonlar hâlâ Admin için anında uygulanır.
        app.MapPost("/api/policies/packs", async (
            HttpRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            using var reader = new StreamReader(request.Body);
            var yaml = await reader.ReadToEndAsync(cancellationToken);

            var parseResult = PolicyPackYamlSerializer.Parse(yaml);
            if (!parseResult.Success)
            {
                return Results.BadRequest(new { message = parseResult.Error });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var pack = new PolicyPack
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = parseResult.Name!,
                Version = parseResult.Version!,
                ContentYaml = yaml,
                IsActive = false,
            };

            foreach (var rule in parseResult.Rules!)
            {
                db.PolicyRules.Add(new PolicyRule
                {
                    Id = Guid.NewGuid(),
                    PolicyPackId = pack.Id,
                    RuleId = rule.RuleId,
                    RuleJson = JsonSerializer.Serialize(new BuiltInRule(rule.RuleId, rule.Category, rule.Severity, rule.Title)),
                    IsEnabled = rule.Enabled,
                });
            }

            db.PolicyPacks.Add(pack);
            await db.SaveChangesAsync(cancellationToken);

            var actorId = principal.GetUserId();
            await audit.LogAsync(tenantId, "PolicyPackImported", nameof(PolicyPack), pack.Id.ToString(), actorId,
                metadata: new { pack.Name, pack.Version, RuleCount = parseResult.Rules.Count });

            return Results.Ok(ToPackSummary(pack));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapGet("/api/policies/packs", async (QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var packs = await db.PolicyPacks
                .Where(p => p.TenantId == tenantId)
                .OrderBy(p => p.CreatedAtUtc)
                .ToListAsync(cancellationToken);

            return Results.Ok(packs.Select(ToPackSummary).ToList());
        }).RequireAuthorization(Policies.AdminOrReviewerOrApprover);

        app.MapPost("/api/policies/packs/{id:guid}/activate", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var targetPack = await db.PolicyPacks
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, cancellationToken);
            if (targetPack is null)
            {
                return Results.NotFound();
            }

            await ActivatePackAsync(db, tenantId, targetPack, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            var actorId = principal.GetUserId();
            await audit.LogAsync(tenantId, "PolicyPackActivated", nameof(PolicyPack), targetPack.Id.ToString(), actorId,
                metadata: new { targetPack.Name, targetPack.Version });

            return Results.Ok(ToPackSummary(targetPack));
        }).RequireAuthorization(Policies.AdminOnly);

        // QODR-0086 — QODR-0075/0076'nın ikisinin de ertelediği "görsel diff"
        // kalemi. İki kaynaktan (var olan bir pack, ya da henüz persist
        // edilmemiş bir YAML önizlemesi) gelen kural listesini, tenant'ın
        // aktif pack'inin kurallarıyla karşılaştıran tek bir diff hesaplama
        // yardımcı metodu (bkz. aşağıdaki `ComputeDiff`) paylaşılır.
        app.MapGet("/api/policies/packs/{id:guid}/diff", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var targetPack = await db.PolicyPacks
                .Include(p => p.Rules)
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, cancellationToken);
            if (targetPack is null)
            {
                return Results.NotFound();
            }

            var activePack = await GetActivePackAsync(db, tenantId, cancellationToken);
            var currentSnapshots = activePack is null ? new List<RuleSnapshot>() : ToSnapshots(activePack.Rules);
            var proposedSnapshots = ToSnapshots(targetPack.Rules);

            return Results.Ok(ComputeDiff(currentSnapshots, proposedSnapshots));
        }).RequireAuthorization(Policies.AdminOrReviewerOrApprover);

        app.MapPost("/api/policies/packs/preview-diff", async (
            HttpRequest request, QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            using var reader = new StreamReader(request.Body);
            var yaml = await reader.ReadToEndAsync(cancellationToken);

            var parseResult = PolicyPackYamlSerializer.Parse(yaml);
            if (!parseResult.Success)
            {
                return Results.BadRequest(new { message = parseResult.Error });
            }

            var activePack = await GetActivePackAsync(db, tenantId, cancellationToken);
            var currentSnapshots = activePack is null ? new List<RuleSnapshot>() : ToSnapshots(activePack.Rules);
            var proposedSnapshots = ToSnapshots(parseResult.Rules!);

            return Results.Ok(ComputeDiff(currentSnapshots, proposedSnapshots));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapGet("/api/policies/packs/{id:guid}/export", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var pack = await db.PolicyPacks
                .Include(p => p.Rules)
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, cancellationToken);
            if (pack is null)
            {
                return Results.NotFound();
            }

            var yaml = PolicyPackYamlSerializer.ToYaml(pack);
            return Results.Text(yaml, "application/x-yaml");
        }).RequireAuthorization(Policies.AdminOnly);

        // QODR-0075 — v6.1 bölüm 10 "policy diff + approval workflow" +
        // "rol bazlı policy approval". Admin/Reviewer bir rule-toggle veya
        // pack-activation değişikliği önerir (hemen uygulanmaz); Admin/
        // Approver (öneriyi yapan kullanıcı hariç — four-eyes) onaylayınca
        // `ApplyRuleToggle`/`ActivatePackAsync` gerçekten çalıştırılır.
        // Yukarıdaki doğrudan `PATCH .../rules/{ruleId}` ve `POST
        // .../packs/{id}/activate` endpoint'leri bilinçli olarak Admin için
        // hâlâ anında çalışır (acil durum/override yetkisi).
        app.MapPost("/api/policies/change-requests", async (
            CreatePolicyChangeRequestRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (!Enum.TryParse<PolicyChangeType>(request.Type, ignoreCase: true, out var type))
            {
                return Results.BadRequest(new { message = $"Unknown change type: '{request.Type}'." });
            }

            if (request.RequiredApprovalCount is { } requiredApprovalCount && (requiredApprovalCount < 1 || requiredApprovalCount > 10))
            {
                return Results.BadRequest(new { message = "RequiredApprovalCount 1-10 aralığında olmalıdır." });
            }

            string targetId;
            string proposedChangeJson;

            if (type == PolicyChangeType.RuleToggle)
            {
                if (string.IsNullOrWhiteSpace(request.RuleId) || request.IsEnabled is null)
                {
                    return Results.BadRequest(new { message = "'ruleId' and 'isEnabled' are required for a RuleToggle change." });
                }

                if (!request.IsEnabled.Value && string.IsNullOrWhiteSpace(request.Reason))
                {
                    return Results.BadRequest(new { message = "Reason is required to propose disabling a rule." });
                }

                var activePack = await GetActivePackAsync(db, tenantId, cancellationToken);
                if (activePack is null || activePack.Rules.All(r => r.RuleId != request.RuleId))
                {
                    return Results.NotFound(new { message = $"Rule '{request.RuleId}' was not found in the active policy pack." });
                }

                targetId = request.RuleId;
                proposedChangeJson = JsonSerializer.Serialize(new RuleToggleChange(request.IsEnabled.Value, request.Reason));
            }
            else
            {
                if (request.PolicyPackId is null)
                {
                    return Results.BadRequest(new { message = "'policyPackId' is required for a PackActivation change." });
                }

                var packExists = await db.PolicyPacks.AnyAsync(
                    p => p.Id == request.PolicyPackId && p.TenantId == tenantId, cancellationToken);
                if (!packExists)
                {
                    return Results.NotFound();
                }

                targetId = request.PolicyPackId.Value.ToString();
                proposedChangeJson = "{}";
            }

            var actorId = principal.GetUserId();
            var changeRequest = new PolicyChangeRequest
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Type = type,
                TargetId = targetId,
                ProposedChangeJson = proposedChangeJson,
                ProposedByUserId = actorId,
                RequiredApprovalCount = request.RequiredApprovalCount ?? 1,
            };

            db.PolicyChangeRequests.Add(changeRequest);
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "PolicyChangeRequested", nameof(PolicyChangeRequest), changeRequest.Id.ToString(), actorId,
                metadata: new { Type = type.ToString(), targetId });

            var created = await ToChangeRequestResponsesAsync([changeRequest], db, tenantId, cancellationToken);
            return Results.Created($"/api/policies/change-requests/{changeRequest.Id}", created[0]);
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapGet("/api/policies/change-requests", async (QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var requests = await db.PolicyChangeRequests
                .Where(r => r.TenantId == tenantId)
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToListAsync(cancellationToken);

            return Results.Ok(await ToChangeRequestResponsesAsync(requests, db, tenantId, cancellationToken));
        }).RequireAuthorization(Policies.AdminOrReviewerOrApprover);

        app.MapPost("/api/policies/change-requests/{id:guid}/approve", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            // QODR-0159 — daha önce tenant kontrolü yoktu: bir tenant'ın Admin/Approver'ı,
            // GUID'sini bildiği başka bir tenant'ın change-request'ini onaylayıp o tenant'ın
            // policy'sini değiştirebiliyordu.
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var changeRequest = await db.PolicyChangeRequests.FindAsync([id], cancellationToken);
            if (changeRequest is null || changeRequest.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (changeRequest.Status != PolicyChangeRequestStatus.Pending)
            {
                return Results.Conflict(new { message = $"Change request is not pending (status: {changeRequest.Status})." });
            }

            var actorId = principal.GetUserId();
            if (actorId is not null && actorId == changeRequest.ProposedByUserId)
            {
                return Results.BadRequest(new { message = "You cannot approve a change request you proposed yourself." });
            }

            // QODR-0116 — "N-of-M": onay her zaman kaydedilir; eşik henüz
            // karşılanmadıysa kayıt `Pending` kalır ve aşağıdaki
            // uygulama adımına (rule toggle/pack activation) hiç girilmez.
            var approvedCount = await GovernanceApprovalHelper.RecordApprovalAsync(
                db, changeRequest.TenantId, GovernanceEntityType.PolicyChangeRequest, changeRequest.Id, actorId, cancellationToken);
            if (approvedCount is null)
            {
                return Results.Conflict(new { message = "You have already approved this change request." });
            }

            if (approvedCount < changeRequest.RequiredApprovalCount)
            {
                await audit.LogAsync(changeRequest.TenantId, "PolicyChangeApprovalRecorded", nameof(PolicyChangeRequest), changeRequest.Id.ToString(), actorId,
                    metadata: new { ApprovedCount = approvedCount, changeRequest.RequiredApprovalCount });

                var partial = await ToChangeRequestResponsesAsync([changeRequest], db, changeRequest.TenantId, cancellationToken);
                return Results.Ok(partial[0]);
            }

            if (changeRequest.Type == PolicyChangeType.RuleToggle)
            {
                var proposed = JsonSerializer.Deserialize<RuleToggleChange>(changeRequest.ProposedChangeJson)!;
                var pack = await GetActivePackAsync(db, changeRequest.TenantId, cancellationToken);
                var rule = pack?.Rules.FirstOrDefault(r => r.RuleId == changeRequest.TargetId);
                if (rule is null)
                {
                    return Results.Conflict(new { message = "Target rule no longer exists in the active policy pack." });
                }

                ApplyRuleToggle(rule, proposed.IsEnabled, proposed.Reason, actorId);
                await audit.LogAsync(changeRequest.TenantId,
                    proposed.IsEnabled ? "PolicyRuleEnabled" : "PolicyRuleDisabled",
                    nameof(PolicyRule), rule.Id.ToString(), actorId, metadata: new { rule.RuleId, proposed.Reason });
            }
            else
            {
                var targetPackId = Guid.Parse(changeRequest.TargetId);
                var targetPack = await db.PolicyPacks
                    .FirstOrDefaultAsync(p => p.Id == targetPackId && p.TenantId == changeRequest.TenantId, cancellationToken);
                if (targetPack is null)
                {
                    return Results.Conflict(new { message = "Target policy pack no longer exists." });
                }

                await ActivatePackAsync(db, changeRequest.TenantId, targetPack, cancellationToken);
                await audit.LogAsync(changeRequest.TenantId, "PolicyPackActivated", nameof(PolicyPack), targetPack.Id.ToString(), actorId,
                    metadata: new { targetPack.Name, targetPack.Version });
            }

            changeRequest.Status = PolicyChangeRequestStatus.Approved;
            changeRequest.ReviewedByUserId = actorId;
            changeRequest.ReviewedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(changeRequest.TenantId, "PolicyChangeApproved", nameof(PolicyChangeRequest), changeRequest.Id.ToString(), actorId);

            var approved = await ToChangeRequestResponsesAsync([changeRequest], db, changeRequest.TenantId, cancellationToken);
            return Results.Ok(approved[0]);
        }).RequireAuthorization(Policies.AdminOrApprover);

        app.MapPost("/api/policies/change-requests/{id:guid}/reject", async (
            Guid id, RejectPolicyChangeRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            // QODR-0159 — bkz. approve uç noktasındaki açıklama (tenant izolasyonu).
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var changeRequest = await db.PolicyChangeRequests.FindAsync([id], cancellationToken);
            if (changeRequest is null || changeRequest.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (changeRequest.Status != PolicyChangeRequestStatus.Pending)
            {
                return Results.Conflict(new { message = $"Change request is not pending (status: {changeRequest.Status})." });
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Results.BadRequest(new { message = "Reason is required to reject a change request." });
            }

            var actorId = principal.GetUserId();

            changeRequest.Status = PolicyChangeRequestStatus.Rejected;
            changeRequest.RejectionReason = request.Reason;
            changeRequest.ReviewedByUserId = actorId;
            changeRequest.ReviewedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(changeRequest.TenantId, "PolicyChangeRejected", nameof(PolicyChangeRequest), changeRequest.Id.ToString(), actorId,
                metadata: new { request.Reason });

            var rejected = await ToChangeRequestResponsesAsync([changeRequest], db, changeRequest.TenantId, cancellationToken);
            return Results.Ok(rejected[0]);
        }).RequireAuthorization(Policies.AdminOrApprover);
    }

    private static async Task<PolicyPack?> GetActivePackAsync(QodrionDbContext db, Guid tenantId, CancellationToken cancellationToken) =>
        await db.PolicyPacks
            .Include(p => p.Rules)
            .Where(p => p.TenantId == tenantId && p.IsActive)
            .OrderByDescending(p => p.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

    private static PolicyPackSummaryResponse ToPackSummary(PolicyPack pack) =>
        new(pack.Id, pack.Name, pack.Version, pack.IsActive, pack.CreatedAtUtc);

    private static PolicyRuleResponse ToResponse(PolicyRule rule)
    {
        var ruleInfo = JsonSerializer.Deserialize<BuiltInRule>(rule.RuleJson);
        return new PolicyRuleResponse(
            rule.Id,
            rule.RuleId,
            ruleInfo?.Category.ToString() ?? "Unknown",
            ruleInfo?.Severity.ToString() ?? "Unknown",
            ruleInfo?.Title ?? rule.RuleId,
            rule.IsEnabled,
            rule.DisabledReason,
            rule.DisabledAtUtc);
    }

    /// <summary>QODR-0038/0075 — hem doğrudan `PATCH .../rules/{ruleId}` hem onaylanan bir change-request tarafından paylaşılır.</summary>
    private static void ApplyRuleToggle(PolicyRule rule, bool isEnabled, string? reason, Guid? actorId)
    {
        if (isEnabled)
        {
            rule.IsEnabled = true;
            rule.DisabledReason = null;
            rule.DisabledAtUtc = null;
            rule.DisabledByUserId = null;
        }
        else
        {
            rule.IsEnabled = false;
            rule.DisabledReason = reason;
            rule.DisabledAtUtc = DateTime.UtcNow;
            rule.DisabledByUserId = actorId;
        }
    }

    /// <summary>QODR-0074/0075 — hem doğrudan `POST .../packs/{id}/activate` hem onaylanan bir change-request tarafından paylaşılır.</summary>
    private static async Task ActivatePackAsync(QodrionDbContext db, Guid tenantId, PolicyPack targetPack, CancellationToken cancellationToken)
    {
        var previouslyActive = await db.PolicyPacks
            .Where(p => p.TenantId == tenantId && p.IsActive && p.Id != targetPack.Id)
            .ToListAsync(cancellationToken);
        foreach (var pack in previouslyActive)
        {
            pack.IsActive = false;
        }

        targetPack.IsActive = true;
    }

    /// <summary>QODR-0075 — `PolicyChangeRequest.ProposedChangeJson`'ın `RuleToggle` şekli.</summary>
    private sealed record RuleToggleChange(bool IsEnabled, string? Reason);

    /// <summary>
    /// QODR-0086 — `PolicyChangeRequestResponse`'a önerinin gerçek içeriğini
    /// (daha önce hiçbir endpoint'in açığa çıkarmadığı) ekler: `RuleToggle`
    /// için aktif pack'ten kural başlığı, `PackActivation` için hedef
    /// pack'in adı/versiyonu. N+1 sorgudan kaçınmak için tüm istekleri tek
    /// seferde, bir aktif-pack + bir toplu pack sorgusuyla çözer.
    /// </summary>
    private static async Task<List<PolicyChangeRequestResponse>> ToChangeRequestResponsesAsync(
        IReadOnlyList<PolicyChangeRequest> requests, QodrionDbContext db, Guid tenantId, CancellationToken cancellationToken)
    {
        var activePack = await GetActivePackAsync(db, tenantId, cancellationToken);

        var targetPackIds = requests
            .Where(r => r.Type == PolicyChangeType.PackActivation && Guid.TryParse(r.TargetId, out _))
            .Select(r => Guid.Parse(r.TargetId))
            .Distinct()
            .ToList();
        var targetPacks = targetPackIds.Count == 0
            ? new Dictionary<Guid, PolicyPack>()
            : await db.PolicyPacks.Where(p => targetPackIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);

        // QODR-0116 — N+1'den kaçınmak için tüm isteklerin onay sayılarını tek sorguda toplu çeker.
        var requestIds = requests.Select(r => r.Id).ToList();
        var approvedCounts = await db.GovernanceApprovals
            .Where(a => a.EntityType == GovernanceEntityType.PolicyChangeRequest && requestIds.Contains(a.EntityId))
            .GroupBy(a => a.EntityId)
            .Select(g => new { EntityId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.EntityId, g => g.Count, cancellationToken);

        return requests.Select(r => ToChangeRequestResponse(r, activePack, targetPacks, approvedCounts.GetValueOrDefault(r.Id))).ToList();
    }

    private static PolicyChangeRequestResponse ToChangeRequestResponse(
        PolicyChangeRequest request, PolicyPack? activePack, IReadOnlyDictionary<Guid, PolicyPack> targetPacks, int approvedCount)
    {
        bool? proposedIsEnabled = null;
        string? ruleTitle = null;
        string? targetPackName = null;
        string? targetPackVersion = null;

        if (request.Type == PolicyChangeType.RuleToggle)
        {
            var proposed = JsonSerializer.Deserialize<RuleToggleChange>(request.ProposedChangeJson);
            proposedIsEnabled = proposed?.IsEnabled;

            var rule = activePack?.Rules.FirstOrDefault(r => r.RuleId == request.TargetId);
            if (rule is not null)
            {
                var ruleInfo = JsonSerializer.Deserialize<BuiltInRule>(rule.RuleJson);
                ruleTitle = ruleInfo?.Title ?? rule.RuleId;
            }
        }
        else if (Guid.TryParse(request.TargetId, out var targetPackId) && targetPacks.TryGetValue(targetPackId, out var targetPack))
        {
            targetPackName = targetPack.Name;
            targetPackVersion = targetPack.Version;
        }

        return new PolicyChangeRequestResponse(
            request.Id,
            request.Type.ToString(),
            request.TargetId,
            request.Status.ToString(),
            request.ProposedByUserId,
            request.CreatedAtUtc,
            request.ReviewedByUserId,
            request.ReviewedAtUtc,
            request.RejectionReason,
            proposedIsEnabled,
            ruleTitle,
            targetPackName,
            targetPackVersion,
            approvedCount,
            request.RequiredApprovalCount);
    }

    /// <summary>QODR-0086 — diff hesaplamasında hem DB'deki bir pack'in hem de henüz persist edilmemiş bir YAML önizlemesinin kurallarını ortak bir şekilde temsil eder.</summary>
    private sealed record RuleSnapshot(string RuleId, string Category, string Severity, string Title, bool IsEnabled);

    private static List<RuleSnapshot> ToSnapshots(IEnumerable<PolicyRule> rules) =>
        rules.Select(r =>
        {
            var info = JsonSerializer.Deserialize<BuiltInRule>(r.RuleJson);
            return new RuleSnapshot(
                r.RuleId,
                info?.Category.ToString() ?? "Unknown",
                info?.Severity.ToString() ?? "Unknown",
                info?.Title ?? r.RuleId,
                r.IsEnabled);
        }).ToList();

    private static List<RuleSnapshot> ToSnapshots(IEnumerable<PolicyPackParsedRule> rules) =>
        rules.Select(r => new RuleSnapshot(r.RuleId, r.Category.ToString(), r.Severity.ToString(), r.Title, r.Enabled)).ToList();

    private static List<PolicyRuleDiffEntry> ComputeDiff(IReadOnlyList<RuleSnapshot> current, IReadOnlyList<RuleSnapshot> proposed)
    {
        var currentById = current.ToDictionary(r => r.RuleId, StringComparer.OrdinalIgnoreCase);
        var proposedById = proposed.ToDictionary(r => r.RuleId, StringComparer.OrdinalIgnoreCase);
        var allRuleIds = currentById.Keys
            .Union(proposedById.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase);

        var entries = new List<PolicyRuleDiffEntry>();
        foreach (var ruleId in allRuleIds)
        {
            var hasCurrent = currentById.TryGetValue(ruleId, out var current_);
            var hasProposed = proposedById.TryGetValue(ruleId, out var proposed_);

            if (hasCurrent && hasProposed)
            {
                var changeType = current_!.Severity == proposed_!.Severity && current_.IsEnabled == proposed_.IsEnabled
                    ? "Unchanged"
                    : "Changed";
                entries.Add(new PolicyRuleDiffEntry(
                    ruleId, changeType, proposed_.Title, current_.Severity, proposed_.Severity, current_.IsEnabled, proposed_.IsEnabled));
            }
            else if (hasProposed)
            {
                entries.Add(new PolicyRuleDiffEntry(ruleId, "Added", proposed_!.Title, null, proposed_.Severity, null, proposed_.IsEnabled));
            }
            else
            {
                entries.Add(new PolicyRuleDiffEntry(ruleId, "Removed", current_!.Title, current_.Severity, null, current_.IsEnabled, null));
            }
        }

        return entries;
    }
}
