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
public class SuppressionExpiryJob(IServiceScopeFactory scopeFactory, ILogger<SuppressionExpiryJob> logger) : BackgroundService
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
                var reopenedCount = await RunOnceAsync(db, audit, stoppingToken);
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

    public static async Task<int> RunOnceAsync(QodrionDbContext db, IAuditLogger audit, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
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

            if (latestSuppression is null || latestSuppression.ExpiresAt > now)
            {
                continue;
            }

            var previousStatus = finding.LifecycleStatus;
            finding.LifecycleStatus = FindingLifecycleStatus.Reopened;
            reopenedCount++;

            var tenantId = finding.ScanRun?.Project?.TenantId ?? Guid.Empty;
            await audit.LogAsync(tenantId, "FindingStatusChanged", nameof(Finding), finding.Id.ToString(),
                actorId: null, metadata: new { From = previousStatus.ToString(), To = "Reopened", Reason = "SuppressionExpired" });
        }

        await db.SaveChangesAsync(cancellationToken);
        return reopenedCount;
    }
}
