using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Remediation;

/// <summary>
/// v6.1 bölüm 13 — 180 günden eski `PatchRun` kayıtlarını (ve varsa
/// ilişkili diff dosyalarını) temizler. `ReportRetentionJob` (QODR-0046)
/// ile aynı desen: günlük `BackgroundService` + test edilebilir statik
/// `RunOnceAsync`. `PatchRun`, `Report`'ta olduğu gibi bir dosya
/// referansı taşıdığı için (`DiffRef`) burada da gerçek silme (DB satırı
/// + dosya) uygulanır.
/// </summary>
public class PatchRunRetentionJob(
    IServiceScopeFactory scopeFactory, ILogger<PatchRunRetentionJob> logger,
    Microsoft.Extensions.Options.IOptions<RetentionOptions>? retention = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    // QODR-0166 — yapılandırılabilir (Retention:PatchRunDays); varsayılan v6.1 değeri.
    private TimeSpan RetentionPeriod => TimeSpan.FromDays((retention?.Value ?? new RetentionOptions()).PatchRunDays);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var deletedCount = await RunOnceAsync(db, RetentionPeriod, stoppingToken);
                if (deletedCount > 0)
                {
                    logger.LogInformation("PatchRunRetentionJob: {Count} patch-run temizlendi.", deletedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // QODR-0159 — host kapanırken yarım kalan iterasyon hata sayılmaz.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PatchRunRetentionJob çalışırken hata oluştu.");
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

    public static async Task<int> RunOnceAsync(QodrionDbContext db, TimeSpan retention, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - retention;
        var expiredPatchRuns = await db.PatchRuns
            .Where(p => p.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var patchRun in expiredPatchRuns)
        {
            if (patchRun.DiffRef is not null && File.Exists(patchRun.DiffRef))
            {
                File.Delete(patchRun.DiffRef);
            }

            db.PatchRuns.Remove(patchRun);
        }

        await db.SaveChangesAsync(cancellationToken);
        return expiredPatchRuns.Count;
    }
}
