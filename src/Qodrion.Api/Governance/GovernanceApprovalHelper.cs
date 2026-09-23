using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Governance;

/// <summary>
/// QODR-0116 — "N-of-M" onay sayacı: `PolicyChangeRequest.Approve` ve
/// `RemediationPlan.Approve` tarafından paylaşılır. Bir onayı kaydeder
/// (aynı kullanıcı ikinci kez onaylarsa `null` döner — çağıran taraf
/// bunu 409'a çevirir) ve o ana kadarki FARKLI onaylayan sayısını
/// döner. Eşiğin (`RequiredApprovalCount`) karşılanıp karşılanmadığına
/// karar vermek ve yan etkileri (rule toggle/pack activation/plan
/// approval) uygulamak çağıran tarafın sorumluluğundadır.
/// </summary>
public static class GovernanceApprovalHelper
{
    public static async Task<int?> RecordApprovalAsync(
        QodrionDbContext db,
        Guid tenantId,
        GovernanceEntityType entityType,
        Guid entityId,
        Guid? approverUserId,
        CancellationToken cancellationToken)
    {
        var alreadyApproved = await db.GovernanceApprovals.AnyAsync(
            a => a.EntityType == entityType && a.EntityId == entityId && a.ApproverUserId == approverUserId,
            cancellationToken);
        if (alreadyApproved)
        {
            return null;
        }

        db.GovernanceApprovals.Add(new GovernanceApproval
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EntityType = entityType,
            EntityId = entityId,
            ApproverUserId = approverUserId,
        });
        await db.SaveChangesAsync(cancellationToken);

        return await db.GovernanceApprovals.CountAsync(
            a => a.EntityType == entityType && a.EntityId == entityId, cancellationToken);
    }

    public static Task<int> GetApprovedCountAsync(
        QodrionDbContext db, GovernanceEntityType entityType, Guid entityId, CancellationToken cancellationToken) =>
        db.GovernanceApprovals.CountAsync(a => a.EntityType == entityType && a.EntityId == entityId, cancellationToken);
}
