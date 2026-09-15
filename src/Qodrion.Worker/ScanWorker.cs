using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Orchestration;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Worker;

/// <summary>
/// project.scan.requested kuyruğunu tüketir, ScanOrchestrator ile tam
/// taramayı çalıştırır, sonucu project.scan.completed kuyruğuna yayınlar.
/// Qodrion.Worker (fingerprint) ve Qodrion.Api.Messaging.ScanResultConsumer
/// ile simetrik tasarım: RabbitMQ erişilemiyorsa süresiz backoff ile
/// tekrar dener, process çökmez.
/// </summary>
public class ScanWorker(IOptions<RabbitMqOptions> options, ILogger<ScanWorker> logger) : BackgroundService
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
            queue: RabbitMqOptions.ScanRequestedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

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
                var request = JsonSerializer.Deserialize<ScanRequested>(json);
                if (request is not null)
                {
                    var result = await ScanOrchestrator.RunAsync(request.Path, request.IgnoreRules, cancellationToken: stoppingToken);
                    var status = DetermineStatus(result);

                    var findings = result.Findings.Select(f => new ScanFindingMessage(
                        f.RuleId, f.Title, f.Category.ToString(), f.Severity.ToString(), f.Confidence.ToString(),
                        f.FilePath, f.LineStart, f.LineEnd, f.EvidenceType, f.EvidenceHash,
                        f.AnalyzerName, f.AnalyzerVersion, f.RemediationHint)).ToList();

                    var completed = new ScanCompleted(
                        request.ScanRunId,
                        request.ProjectId,
                        status,
                        result.Reason,
                        result.TechStack is null ? null : JsonSerializer.Serialize(result.TechStack),
                        findings);

                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: RabbitMqOptions.ScanCompletedQueue,
                        body: body,
                        cancellationToken: stoppingToken);

                    logger.LogInformation(
                        "Scan tamamlandı: ScanRunId={ScanRunId} Status={Status} FindingCount={FindingCount}",
                        request.ScanRunId, status, findings.Count);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ScanRequested mesajı işlenemedi.");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ScanRequestedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// QODR-0056 — RabbitMQ/DI'dan bağımsız, doğrudan test edilebilir statik
    /// metot: bir analyzer başarısız olduğunda (ama en az biri hayatta
    /// kaldığında) `PartialCompleted`, hiçbiri desteklenmediğinde `Failed`,
    /// aksi halde `Completed` döner.
    /// </summary>
    public static string DetermineStatus(ScanOrchestrationResult result) =>
        !result.Supported
            ? "Failed"
            : result.HasPartialFailure
                ? "PartialCompleted"
                : "Completed";
}
