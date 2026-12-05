using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Remediation;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Api.Messaging;

/// <summary>
/// Worker'ın ürettiği dry-run sonucunu (remediation.dryrun.completed
/// kuyruğu) tüketip PatchRun.Status'u günceller, diff metnini diske
/// yazıp DiffRef'e kaydeder. Tasarım ScanResultConsumer ile simetriktir.
/// </summary>
public class RemediationResultConsumer(
    IOptions<RabbitMqOptions> rabbitOptions,
    IOptions<RemediationOptions> remediationOptions,
    IServiceScopeFactory scopeFactory,
    ILogger<RemediationResultConsumer> logger) : BackgroundService
{
    private readonly RabbitMqOptions _rabbitOptions = rabbitOptions.Value;
    private readonly RemediationOptions _remediationOptions = remediationOptions.Value;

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
            HostName = _rabbitOptions.Host,
            Port = _rabbitOptions.Port,
            UserName = _rabbitOptions.Username,
            Password = _rabbitOptions.Password,
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.RemediationDryRunCompletedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                using var correlationScope = Correlation.BeginScope(logger, ea.BasicProperties);
                using var activity = Correlation.StartConsume(Qodrion.Api.Observability.QodrionMetrics.Source, "remediation.result.consume", ea.BasicProperties, RabbitMqOptions.RemediationDryRunCompletedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<RemediationDryRunCompleted>(json);
                if (message is not null)
                {
                    await HandleAsync(message, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "RemediationDryRunCompleted mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.RemediationDryRunCompletedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.RemediationDryRunCompletedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(RemediationDryRunCompleted message, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        await HandleMessageAsync(db, audit, logger, message, _remediationOptions.StorageRoot, cancellationToken);
    }

    /// <summary>
    /// Asıl işleme mantığı — RabbitMQ/DI'dan bağımsız, doğrudan test
    /// edilebilir statik metot (`ScanResultConsumer.HandleMessageAsync`
    /// deseniyle aynı, QODR-0039).
    /// </summary>
    public static async Task HandleMessageAsync(
        QodrionDbContext db, IAuditLogger audit, ILogger logger, RemediationDryRunCompleted message,
        string storageRoot, CancellationToken cancellationToken)
    {
        var patchRun = await db.PatchRuns.FindAsync([message.PatchRunId], cancellationToken);
        if (patchRun is null)
        {
            logger.LogWarning("RemediationDryRunCompleted: PatchRun bulunamadı (PatchRunId={PatchRunId}).", message.PatchRunId);
            return;
        }

        var plan = await db.RemediationPlans.FindAsync([patchRun.RemediationPlanId], cancellationToken);
        if (plan is null)
        {
            logger.LogWarning("RemediationDryRunCompleted: RemediationPlan bulunamadı (PatchRunId={PatchRunId}).", message.PatchRunId);
            return;
        }

        // QODR-0160 — en az bir kez teslim: sonuçlanmış bir PatchRun ikinci sonuçla ezilmez.
        if (patchRun.Status is PatchRunStatus.DryRunSucceeded or PatchRunStatus.DryRunFailed or PatchRunStatus.Failed)
        {
            logger.LogInformation(
                "RemediationDryRunCompleted: PatchRun zaten sonuçlanmış ({Status}), yinelenen sonuç yok sayıldı (PatchRunId={PatchRunId}).",
                patchRun.Status, message.PatchRunId);
            return;
        }

        if (!Enum.TryParse<PatchRunStatus>(message.Status, ignoreCase: true, out var status)
            || status is not (PatchRunStatus.DryRunSucceeded or PatchRunStatus.DryRunFailed))
        {
            logger.LogWarning("RemediationDryRunCompleted: bilinmeyen Status={Status} (PatchRunId={PatchRunId}).", message.Status, message.PatchRunId);
            status = PatchRunStatus.Failed;
        }

        patchRun.Status = status;
        patchRun.ValidationDiagnostics = message.ValidationDiagnostics;
        patchRun.BuildOutcome = message.BuildOutcome;
        patchRun.BranchSuggestion = message.BranchSuggestion;
        patchRun.CompletedAtUtc = DateTime.UtcNow;

        if (message.DiffText is not null)
        {
            Directory.CreateDirectory(storageRoot);
            var filePath = Path.Combine(storageRoot, $"{patchRun.Id}.diff");
            await File.WriteAllTextAsync(filePath, message.DiffText, cancellationToken);
            patchRun.DiffRef = filePath;
        }

        await db.SaveChangesAsync(cancellationToken);

        if (status == PatchRunStatus.DryRunSucceeded)
        {
            await audit.LogAsync(plan.TenantId, "DryRunCompleted", nameof(PatchRun), patchRun.Id.ToString(), actorId: null);

            if (patchRun.DiffRef is not null)
            {
                await audit.LogAsync(plan.TenantId, "PatchGenerated", nameof(PatchRun), patchRun.Id.ToString(), actorId: null,
                    metadata: new { patchRun.DiffRef });
            }
        }
        else
        {
            await audit.LogAsync(plan.TenantId, "DryRunFailed", nameof(PatchRun), patchRun.Id.ToString(), actorId: null,
                metadata: new { message.ValidationDiagnostics, message.BuildOutcome });
        }
    }
}
