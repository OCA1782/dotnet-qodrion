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
        app.MapGet("/api/policies/active", async (QodrionDbContext db) =>
        {
            var pack = await GetActivePackAsync(db);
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
            ClaimsPrincipal principal) =>
        {
            var pack = await GetActivePackAsync(db);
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

            await db.SaveChangesAsync();

            var action = request.IsEnabled ? "PolicyRuleEnabled" : "PolicyRuleDisabled";
            await audit.LogAsync(pack.TenantId, action, nameof(PolicyRule), rule.Id.ToString(), actorId,
                metadata: new { rule.RuleId, request.Reason });

            return Results.Ok(ToResponse(rule));
        }).RequireAuthorization(Policies.AdminOnly);
    }

    private static async Task<PolicyPack?> GetActivePackAsync(QodrionDbContext db) =>
        await db.PolicyPacks
            .Include(p => p.Rules)
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.CreatedAtUtc)
            .FirstOrDefaultAsync();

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
