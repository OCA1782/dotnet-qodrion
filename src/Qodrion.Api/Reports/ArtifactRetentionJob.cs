using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Reports;

/// <summary>
/// QODR-0119 — v6.1 §13/§14 "ArtifactRetentionJob" (dokümanın kendi
/// isimlendirmesi). İki bağımsız, farklı retention süreli sweep'i
/// tek bir günlük job'da toplar: `RawAnalyzerOutput` (30 gün, "raw
/// analyzer output") ve `ScanRun.FileHashesJson` (7 gün, "temporary
/// scan artifact" — QODR-0117'nin incremental-scan bookkeeping alanı).
/// `ReportRetentionJob`/`PromptRunRetentionJob` ile aynı desen: günlük
/// `BackgroundService` + test edilebilir statik `RunOnceAsync` metotları.
/// </summary>
public class ArtifactRetentionJob(
    IServiceScopeFactory scopeFactory, ILogger<ArtifactRetentionJob> logger,
    Microsoft.Extensions.Options.IOptions<RetentionOptions>? retention = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    // QODR-0166 — yapılandırılabilir (Retention:RawAnalyzerOutputDays / ScanArtifactDays); varsayılanlar v6.1 değeri.
    private TimeSpan RawAnalyzerOutputRetentionPeriod => TimeSpan.FromDays((retention?.Value ?? new RetentionOptions()).RawAnalyzerOutputDays);
    private TimeSpan ScanArtifactRetentionPeriod => TimeSpan.FromDays((retention?.Value ?? new RetentionOptions()).ScanArtifactDays);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

                var deletedRawOutputCount = await RunRawAnalyzerOutputSweepAsync(db, RawAnalyzerOutputRetentionPeriod, stoppingToken);
                if (deletedRawOutputCount > 0)
                {
                    logger.LogInformation("ArtifactRetentionJob: {Count} raw analyzer output temizlendi.", deletedRawOutputCount);
                }

                var clearedScanArtifactCount = await RunScanArtifactSweepAsync(db, ScanArtifactRetentionPeriod, stoppingToken);
                if (clearedScanArtifactCount > 0)
                {
                    logger.LogInformation("ArtifactRetentionJob: {Count} scan'in FileHashesJson'ı temizlendi.", clearedScanArtifactCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // QODR-0159 — host kapanırken yarım kalan iterasyon hata sayılmaz.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ArtifactRetentionJob çalışırken hata oluştu.");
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

    public static async Task<int> RunRawAnalyzerOutputSweepAsync(QodrionDbContext db, TimeSpan retention, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - retention;
        var expired = await db.RawAnalyzerOutputs
            .Where(r => r.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        db.RawAnalyzerOutputs.RemoveRange(expired);
        await db.SaveChangesAsync(cancellationToken);

        return expired.Count;
    }

    /// <summary>
    /// `ScanRun`'ın kendisi (kullanıcı-görünür scan geçmişi) SİLİNMEZ —
    /// yalnızca artık hiçbir incremental scan'in referans almayacağı
    /// `FileHashesJson` bookkeeping alanı `null`'a çekilir.
    /// </summary>
    public static async Task<int> RunScanArtifactSweepAsync(QodrionDbContext db, TimeSpan retention, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - retention;
        var expired = await db.ScanRuns
            .Where(s => s.FileHashesJson != null && s.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var scanRun in expired)
        {
            scanRun.FileHashesJson = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        return expired.Count;
    }
}
