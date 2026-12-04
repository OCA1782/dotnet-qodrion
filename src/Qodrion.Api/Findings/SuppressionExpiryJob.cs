using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Findings;

/// <summary>
/// v6.1 bölüm 8.5 — süresi dolan `Suppressed`/`AcceptedRisk` bulgularını
/// günlük olarak `Reopened`'a çevirir. `RunOnceAsync` DI/host olmadan da
/// çağrılabilir (testlerde manuel tetiklemek için — bkz. QODR-0029
/// doğrulama notu).
/// </summary>
public class SuppressionExpiryJob(
    IServiceScopeFactory scopeFactory, ILogger<SuppressionExpiryJob> logger,
    Microsoft.Extensions.Options.IOptions<GovernanceOptions>? governance = null,
    Microsoft.Extensions.Options.IOptions<RetentionOptions>? retention = null,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();
                var reopenedCount = await RunOnceAsync(
                    db, audit, stoppingToken, (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime, governance?.Value, retention?.Value);
                if (reopenedCount > 0)
                {
                    logger.LogInformation("SuppressionExpiryJob: {Count} bulgu Reopened yapıldı.", reopenedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // QODR-0159 — host kapanırken yarım kalan iterasyon hata sayılmaz.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "SuppressionExpiryJob çalışırken hata oluştu.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Günlük tur (v6.1 §14): (1) süresi YAKLAŞAN kayıtlar için bir kez <c>SuppressionExpiring</c> (NotifySentAt işaretlenir),
    /// (2) süresi DOLANLAR <c>Reopened</c>, (3) bitişinden <see cref="RetentionOptions.SuppressionDaysAfterExpiry"/> gün geçen
    /// Suppression KAYITLARI temizlenir (bulgu ve audit silinmez). Dönen değer: Reopened yapılan bulgu sayısı.
    /// </summary>
    public static async Task<int> RunOnceAsync(
        QodrionDbContext db, IAuditLogger audit, CancellationToken cancellationToken = default,
        DateTime? nowUtc = null, GovernanceOptions? governance = null, RetentionOptions? retention = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        governance ??= new GovernanceOptions();
        retention ??= new RetentionOptions();
        var candidates = await db.Findings
            .Include(f => f.ScanRun)
            .ThenInclude(s => s!.Project)
            .Where(f => f.LifecycleStatus == FindingLifecycleStatus.Suppressed || f.LifecycleStatus == FindingLifecycleStatus.AcceptedRisk)
            .ToListAsync(cancellationToken);

        var reopenedCount = 0;

        foreach (var finding in candidates)
        {
            var latestSuppression = await db.Suppressions
                .Where(s => s.FindingId == finding.Id)
                .OrderByDescending(s => s.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

            if (latestSuppression is null)
            {
                continue;
            }

            var tenantId = finding.ScanRun?.Project?.TenantId ?? Guid.Empty;

            if (latestSuppression.ExpiresAt > now)
            {
                // Yaklaşan bitiş: bir kez bildir (idempotent: NotifySentAt).
                if (latestSuppression.NotifySentAt is null
                    && latestSuppression.ExpiresAt <= now.AddDays(governance.SuppressionExpiringNoticeDays))
                {
                    latestSuppression.NotifySentAt = now;
                    await audit.LogAsync(tenantId, "SuppressionExpiring", nameof(Finding), finding.Id.ToString(),
                        actorId: null, metadata: new
                        {
                            Status = finding.LifecycleStatus.ToString(),
                            ExpiresAt = latestSuppression.ExpiresAt,
                            DaysLeft = (int)Math.Ceiling((latestSuppression.ExpiresAt - now).TotalDays),
                        });
                }

                continue;
            }

            var previousStatus = finding.LifecycleStatus;
            finding.LifecycleStatus = FindingLifecycleStatus.Reopened;
            reopenedCount++;

            await audit.LogAsync(tenantId, "FindingStatusChanged", nameof(Finding), finding.Id.ToString(),
                actorId: null, metadata: new { From = previousStatus.ToString(), To = "Reopened", Reason = "SuppressionExpired" });
        }

        // Kayıt saklama: Expiry + N gün (v6.1 §13 "Suppression record: Expiry + 365 gün"). Yalnızca Suppression satırları silinir.
        var purgeBefore = now.AddDays(-retention.SuppressionDaysAfterExpiry);
        var stale = await db.Suppressions.Where(s => s.ExpiresAt < purgeBefore).ToListAsync(cancellationToken);
        if (stale.Count > 0)
        {
            db.Suppressions.RemoveRange(stale);
        }

        await db.SaveChangesAsync(cancellationToken);
        return reopenedCount;
    }
}
