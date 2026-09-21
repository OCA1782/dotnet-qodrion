using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Api.Messaging;

/// <summary>
/// Worker'ın ürettiği scan sonucunu (project.scan.completed kuyruğu)
/// tüketip ScanRun.Status'u ve Finding kayıtlarını günceller. Tasarım
/// ProjectFingerprintResultConsumer ile simetriktir (bkz. o sınıf).
/// </summary>
public class ScanResultConsumer(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ScanResultConsumer> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "RabbitMQ bağlantısı kurulamadı/koptu; 10 saniye sonra tekrar denenecek.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.Username,
            Password = _options.Password,
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.ScanCompletedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<ScanCompleted>(json);
                if (message is not null)
                {
                    await HandleAsync(message, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ScanCompleted mesajı işlenemedi.");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ScanCompletedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(ScanCompleted message, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        await HandleMessageAsync(db, audit, logger, message, cancellationToken);
    }

    /// <summary>
    /// Asıl işleme mantığı — RabbitMQ/DI'dan bağımsız, doğrudan test
    /// edilebilir statik metot (`SuppressionExpiryJob.RunOnceAsync` ile
    /// aynı desen).
    /// </summary>
    public static async Task HandleMessageAsync(
        QodrionDbContext db, IAuditLogger audit, ILogger logger, ScanCompleted message, CancellationToken cancellationToken)
    {
        var scanRun = await db.ScanRuns.FindAsync([message.ScanRunId], cancellationToken);
        if (scanRun is null)
        {
            logger.LogWarning("ScanCompleted: ScanRun bulunamadı (ScanRunId={ScanRunId}).", message.ScanRunId);
            return;
        }

        // QODR-0105 — kullanıcı bu scan'i iptal etmiş; Worker'dan geç
        // gelen bu sonuç görmezden gelinir (durum değiştirilmez, bulgu/
        // risk skoru persist edilmez).
        if (scanRun.Status == ScanStatus.Cancelled)
        {
            logger.LogInformation(
                "ScanCompleted: ScanRun daha önce iptal edilmiş, geç gelen sonuç yok sayıldı (ScanRunId={ScanRunId}).",
                message.ScanRunId);
            return;
        }

        if (!Enum.TryParse<ScanStatus>(message.Status, ignoreCase: true, out var status))
        {
            logger.LogWarning("ScanCompleted: bilinmeyen Status={Status} (ScanRunId={ScanRunId}).", message.Status, message.ScanRunId);
            status = ScanStatus.Failed;
        }

        scanRun.Status = status;
        scanRun.FinishedAtUtc = DateTime.UtcNow;

        // v6.1 bölüm 10 — Policy Lite: aktif pack'te disable edilmiş bir
        // kuralın bulguları DB'ye yazılmaz ve risk skoruna dahil edilmez.
        // Yalnızca bu andan sonra tamamlanan scan'leri etkiler; geçmiş
        // scan'lerdeki bulgular geriye dönük değiştirilmez (bilinçli MVP
        // kararı, bkz. QODR-0039).
        var disabledRuleIds = await db.PolicyRules
            .Where(r => r.PolicyPack!.IsActive && !r.IsEnabled)
            .Select(r => r.RuleId)
            .ToListAsync(cancellationToken);
        var disabledRuleIdSet = disabledRuleIds.ToHashSet();

        var newFindings = new List<Finding>();
        var filteredByPolicyCount = 0;
        foreach (var f in message.Findings)
        {
            if (disabledRuleIdSet.Contains(f.RuleId))
            {
                filteredByPolicyCount++;
                continue;
            }

            var finding = new Finding
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                RuleId = f.RuleId,
                Title = f.Title,
                Category = Enum.Parse<FindingCategory>(f.Category, ignoreCase: true),
                Severity = Enum.Parse<FindingSeverity>(f.Severity, ignoreCase: true),
                Confidence = Enum.Parse<FindingConfidence>(f.Confidence, ignoreCase: true),
                FilePath = f.FilePath,
                LineStart = f.LineStart,
                LineEnd = f.LineEnd,
                EvidenceType = f.EvidenceType,
                EvidenceHash = f.EvidenceHash,
                AnalyzerName = f.AnalyzerName,
                AnalyzerVersion = f.AnalyzerVersion,
                RemediationHint = f.RemediationHint,
            };
            newFindings.Add(finding);
            db.Findings.Add(finding);
        }

        scanRun.ScoreSummaryJson = JsonSerializer.Serialize(new
        {
            findingCount = newFindings.Count,
            bySeverity = newFindings
                .GroupBy(f => f.Severity.ToString())
                .ToDictionary(g => g.Key, g => g.Count()),
            filteredByPolicyCount,
            reason = message.Reason,
        });

        var project = await db.Projects.FindAsync([message.ProjectId], cancellationToken);
        if (project is not null && message.TechStackJson is not null)
        {
            project.TechStackJson = message.TechStackJson;
        }

        if (project is not null && newFindings.Count > 0)
        {
            // v6.1 bölüm 8.5: Fixed olarak işaretlenmiş bir bulgu, aynı
            // rule_id+file_path ile bu projenin sonraki bir scan'inde
            // tekrar tespit edilirse Reopened'a döner.
            var ruleFilePairs = newFindings.Select(f => (f.RuleId, f.FilePath)).Distinct().ToList();
            var previouslyFixed = await db.Findings
                .Include(f => f.ScanRun)
                .Where(f => f.LifecycleStatus == FindingLifecycleStatus.Fixed && f.ScanRun!.ProjectId == project.Id)
                .ToListAsync(cancellationToken);

            foreach (var oldFinding in previouslyFixed)
            {
                if (!ruleFilePairs.Contains((oldFinding.RuleId, oldFinding.FilePath)))
                {
                    continue;
                }

                oldFinding.LifecycleStatus = FindingLifecycleStatus.Reopened;
                await audit.LogAsync(project.TenantId, "FindingStatusChanged", nameof(Finding), oldFinding.Id.ToString(),
                    actorId: null, metadata: new { From = "Fixed", To = "Reopened", Reason = "ReappearedInScan", ScanRunId = scanRun.Id });
            }
        }

        if (project is not null && status is ScanStatus.Completed or ScanStatus.PartialCompleted)
        {
            var riskResult = RiskScoreCalculator.Calculate(newFindings, project.Criticality);

            // QODR-0082: tenant başına yapılandırılabilir gate eşikleri;
            // hiç özelleştirilmemiş bir tenant için (kayıt yok) davranış
            // önceki sabit-kod eşikleriyle birebir aynı kalır (GateEvaluator
            // varsayılan parametreleri).
            var gateConfig = await db.GateThresholdConfigs
                .FirstOrDefaultAsync(g => g.TenantId == project.TenantId, cancellationToken);
            var gateResult = gateConfig is null
                ? GateEvaluator.Evaluate(riskResult.OverallScore, newFindings)
                : GateEvaluator.Evaluate(riskResult.OverallScore, newFindings, gateConfig.WarnThreshold, gateConfig.BlockThreshold);
            var legacyIndex = LegacyObsolescenceIndexCalculator.Calculate(newFindings);
            var factors = riskResult.Factors with { LegacyObsolescenceIndex = legacyIndex };

            db.RiskScores.Add(new RiskScore
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                OverallScore = riskResult.OverallScore,
                FactorsJson = JsonSerializer.Serialize(factors),
                GateResult = gateResult,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
