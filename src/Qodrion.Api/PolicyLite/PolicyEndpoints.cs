using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.PolicyLite;

/// <summary>
/// v6.1 bölüm 10 — "Policy version görüntüleme: Var" ve "Rule
/// enable/disable: Sınırlı, yalnızca Admin." Dokümanda bu endpoint'ler
/// tanımlı değildi; bu görevde (QODR-0038) sıfırdan tasarlandı. Bölüm 4
/// Settings ekranının Admin-only olması nedeniyle hem görüntüleme hem
/// toggle Admin-only uygulanır.
/// </summary>
public static class PolicyEndpoints
{
    public static void MapPolicyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/policies/active", async (QodrionDbContext db, CancellationToken cancellationToken) =>
        {
            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var pack = await GetActivePackAsync(db, tenant.Id, cancellationToken);
            if (pack is null)
            {
                return Results.NotFound(new { message = "No active policy pack found." });
            }

            var rules = pack.Rules.OrderBy(r => r.RuleId).Select(ToResponse).ToList();
            return Results.Ok(new ActivePolicyResponse(pack.Id, pack.Name, pack.Version, rules));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapPatch("/api/policies/rules/{ruleId}", async (
            string ruleId,
            UpdatePolicyRuleRequest request,
            QodrionDbContext db,
            IAuditLogger audit,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var pack = await GetActivePackAsync(db, tenant.Id, cancellationToken);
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

            if (request.IsEnabled)
            {
                rule.IsEnabled = true;
                rule.DisabledReason = null;
                rule.DisabledAtUtc = null;
                rule.DisabledByUserId = null;
            }
            else
            {
                rule.IsEnabled = false;
                rule.DisabledReason = request.Reason;
                rule.DisabledAtUtc = DateTime.UtcNow;
                rule.DisabledByUserId = actorId;
            }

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

            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var pack = new PolicyPack
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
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
            await audit.LogAsync(tenant.Id, "PolicyPackImported", nameof(PolicyPack), pack.Id.ToString(), actorId,
                metadata: new { pack.Name, pack.Version, RuleCount = parseResult.Rules.Count });

            return Results.Ok(ToPackSummary(pack));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapGet("/api/policies/packs", async (QodrionDbContext db, CancellationToken cancellationToken) =>
        {
            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var packs = await db.PolicyPacks
                .Where(p => p.TenantId == tenant.Id)
                .OrderBy(p => p.CreatedAtUtc)
                .ToListAsync(cancellationToken);

            return Results.Ok(packs.Select(ToPackSummary).ToList());
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapPost("/api/policies/packs/{id:guid}/activate", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var targetPack = await db.PolicyPacks
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenant.Id, cancellationToken);
            if (targetPack is null)
            {
                return Results.NotFound();
            }

            var previouslyActive = await db.PolicyPacks
                .Where(p => p.TenantId == tenant.Id && p.IsActive && p.Id != id)
                .ToListAsync(cancellationToken);
            foreach (var pack in previouslyActive)
            {
                pack.IsActive = false;
            }

            targetPack.IsActive = true;
            await db.SaveChangesAsync(cancellationToken);

            var actorId = principal.GetUserId();
            await audit.LogAsync(tenant.Id, "PolicyPackActivated", nameof(PolicyPack), targetPack.Id.ToString(), actorId,
                metadata: new { targetPack.Name, targetPack.Version });

            return Results.Ok(ToPackSummary(targetPack));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapGet("/api/policies/packs/{id:guid}/export", async (Guid id, QodrionDbContext db, CancellationToken cancellationToken) =>
        {
            var tenant = await db.Tenants.FirstAsync(cancellationToken);
            var pack = await db.PolicyPacks
                .Include(p => p.Rules)
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenant.Id, cancellationToken);
            if (pack is null)
            {
                return Results.NotFound();
            }

            var yaml = PolicyPackYamlSerializer.ToYaml(pack);
            return Results.Text(yaml, "application/x-yaml");
        }).RequireAuthorization(Policies.AdminOnly);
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
}
