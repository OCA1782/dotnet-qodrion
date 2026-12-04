using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Observability;

namespace Qodrion.Api.Messaging;

public class ReconcilerOptions
{
    public const string SectionName = "Reconciler";

    public bool Enabled { get; set; } = true;

    /// <summary>Bu süreden uzun süredir bitmemiş bir iş "takılı" sayılır.</summary>
    public int StuckAfterMinutes { get; set; } = 60;

    public int CheckEveryMinutes { get; set; } = 5;
}

/// <summary>
/// QODR-0161 — takılı iş bekçisi. Worker çökerse, mesaj dead-letter'a giderse ya da broker uzun süre
/// kapalı kalırsa bir ScanRun/PatchRun sonsuza dek "Queued/Running" kalabilirdi; kullanıcı bunu
/// asla göremezdi. Bekçi, <see cref="ReconcilerOptions.StuckAfterMinutes"/> aşan işleri
/// <c>Failed</c> yapar, bitiş zamanını yazar ve audit'e <c>ScanRunTimedOut</c>/<c>PatchRunTimedOut</c> düşer.
/// (Yeniden kuyruğa alma bilerek YAPILMAZ: kimlik doğrulamalı Git URL'si DB'de tutulmadığından
/// aynı mesaj yeniden üretilemez; kullanıcı taramayı yeniden başlatır.)
/// </summary>
public class StuckJobReconciler(
    IServiceScopeFactory scopeFactory, IOptions<ReconcilerOptions> options, ILogger<StuckJobReconciler> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();
                var count = await RunOnceAsync(db, audit, TimeSpan.FromMinutes(settings.StuckAfterMinutes),
                    (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime, stoppingToken);
                if (count > 0)
                {
                    logger.LogWarning("StuckJobReconciler: {Count} takılı iş Failed yapıldı.", count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "StuckJobReconciler çalışırken hata oluştu.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(settings.CheckEveryMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public static async Task<int> RunOnceAsync(
        QodrionDbContext db, IAuditLogger audit, TimeSpan stuckAfter, DateTime now, CancellationToken cancellationToken = default)
    {
        var cutoff = now - stuckAfter;
        var count = 0;

        var stuckScans = await db.ScanRuns
            .Include(s => s.Project)
            .Where(s => (s.Status == ScanStatus.Queued || s.Status == ScanStatus.DiscoveryRunning
                         || s.Status == ScanStatus.AnalyzerRunning || s.Status == ScanStatus.RiskScoring)
                        && s.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);
        foreach (var scan in stuckScans)
        {
            var previous = scan.Status;
            scan.Status = ScanStatus.Failed;
            scan.FinishedAtUtc = now;
            count++;
            if (scan.Project is not null)
            {
                await audit.LogAsync(scan.Project.TenantId, "ScanRunTimedOut", nameof(ScanRun), scan.Id.ToString(), null,
                    new { PreviousStatus = previous.ToString(), StuckMinutes = (int)(now - scan.CreatedAtUtc).TotalMinutes });
            }
        }

        var stuckPatchRuns = await db.PatchRuns
            .Include(p => p.RemediationPlan)
            .Where(p => (p.Status == PatchRunStatus.Queued || p.Status == PatchRunStatus.DryRunning) && p.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);
        foreach (var patchRun in stuckPatchRuns)
        {
            var previous = patchRun.Status;
            patchRun.Status = PatchRunStatus.Failed;
            patchRun.CompletedAtUtc = now;
            patchRun.ValidationDiagnostics ??= "Zaman aşımı: iş beklenen sürede tamamlanmadı (Worker erişilemez olabilir).";
            count++;
            if (patchRun.RemediationPlan is not null)
            {
                await audit.LogAsync(patchRun.RemediationPlan.TenantId, "PatchRunTimedOut", nameof(PatchRun), patchRun.Id.ToString(), null,
                    new { PreviousStatus = previous.ToString() });
            }
        }

        if (count > 0)
        {
            QodrionMetrics.StuckJobsFailed.Add(count);
            await db.SaveChangesAsync(cancellationToken);
        }

        return count;
    }
}
