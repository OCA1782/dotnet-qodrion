using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Remediation;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Worker;

/// <summary>
/// remediation.dryrun.requested kuyruğunu tüketir, RemediationProcessor
/// ile şablon uygulama + dry-run doğrulamasını çalıştırır, sonucu
/// remediation.dryrun.completed kuyruğuna yayınlar. ScanWorker ile aynı
/// dayanıklılık deseni: RabbitMQ erişilemiyorsa süresiz backoff ile
/// tekrar dener, process çökmez.
/// </summary>
public class RemediationWorker(IOptions<RabbitMqOptions> options, IRemediationBuildVerifier buildVerifier, ILogger<RemediationWorker> logger) : BackgroundService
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
            queue: RabbitMqOptions.RemediationDryRunRequestedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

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
                using var activity = Correlation.StartConsume(WorkerTelemetry.Source, "remediation.dryrun.process", ea.BasicProperties, RabbitMqOptions.RemediationDryRunRequestedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<RemediationDryRunRequested>(json);
                if (request is not null)
                {
                    activity?.SetTag("qodrion.patch_run_id", request.PatchRunId);
                    var completed = await RemediationProcessor.ProcessAsync(request.Path, request, buildVerifier, stoppingToken);
                    WorkerTelemetry.DryRuns.Add(1,
                        new KeyValuePair<string, object?>("status", completed.Status), new KeyValuePair<string, object?>("build_outcome", completed.BuildOutcome ?? "none"));

                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: RabbitMqOptions.RemediationDryRunCompletedQueue,
                        mandatory: false,
                        basicProperties: Correlation.PublishProperties(),
                        body: body,
                        cancellationToken: stoppingToken);

                    logger.LogInformation(
                        "Remediation dry-run tamamlandı: PatchRunId={PatchRunId} Status={Status} Build={Build}",
                        request.PatchRunId, completed.Status, completed.BuildOutcome);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "RemediationDryRunRequested mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.RemediationDryRunRequestedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.RemediationDryRunRequestedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
