using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Worker;

/// <summary>
/// project.fingerprint kuyruğunu tüketir, ProjectFingerprintScanner ile
/// tarama yapar, sonucu project.fingerprint.completed kuyruğuna yayınlar.
/// RabbitMQ erişilemiyorsa süresiz backoff ile tekrar dener; process
/// çökmez (bkz. Qodrion.Api.Messaging.ProjectFingerprintResultConsumer
/// ile simetrik tasarım).
/// </summary>
public class Worker(IOptions<RabbitMqOptions> options, IGitCloneExecutor gitCloneExecutor, ILogger<Worker> logger) : BackgroundService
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
            queue: RabbitMqOptions.ProjectFingerprintQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.ProjectFingerprintCompletedQueue,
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
                using var activity = Correlation.StartConsume(WorkerTelemetry.Source, "fingerprint.process", ea.BasicProperties, RabbitMqOptions.ProjectFingerprintQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<ProjectFingerprintRequested>(json);
                if (request is not null)
                {
                    // QODR-0151 — ScanWorker'daki ile aynı desen: GitUrl
                    // verilmişse önce geçici bir klasöre clone edilir,
                    // fingerprint o klasöre karşı çalışır, sonra klon silinir.
                    string? tempCloneDir = null;
                    FingerprintScanResult result;

                    if (!string.IsNullOrEmpty(request.GitUrl))
                    {
                        try
                        {
                            tempCloneDir = await gitCloneExecutor.CloneAsync(
                                request.GitUrl, request.GitRef, TimeSpan.FromSeconds(120), stoppingToken);
                            result = ProjectFingerprintScanner.Scan(tempCloneDir, request.IgnoreRules);
                        }
                        catch (GitCloneException ex)
                        {
                            logger.LogWarning(
                                "Git clone başarısız oldu: ProjectId={ProjectId} Reason={Reason}", request.ProjectId, ex.Message);
                            result = new FingerprintScanResult(false, ex.Message, null);
                        }
                        finally
                        {
                            if (tempCloneDir is not null)
                            {
                                try
                                {
                                    Directory.Delete(tempCloneDir, recursive: true);
                                }
                                catch (Exception ex)
                                {
                                    logger.LogWarning(ex, "Geçici clone klasörü silinemedi: ProjectId={ProjectId}", request.ProjectId);
                                }
                            }
                        }
                    }
                    else
                    {
                        result = ProjectFingerprintScanner.Scan(request.Path, request.IgnoreRules);
                    }

                    var completed = new ProjectFingerprintCompleted(
                        request.ProjectId,
                        result.Supported,
                        result.Reason,
                        result.TechStack is null ? null : JsonSerializer.Serialize(result.TechStack));

                    WorkerTelemetry.Fingerprints.Add(1, new KeyValuePair<string, object?>("supported", result.Supported));
                    activity?.SetTag("qodrion.project_id", request.ProjectId);

                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: RabbitMqOptions.ProjectFingerprintCompletedQueue,
                        mandatory: false,
                        basicProperties: Correlation.PublishProperties(),
                        body: body,
                        cancellationToken: stoppingToken);

                    logger.LogInformation(
                        "Fingerprint tamamlandı: ProjectId={ProjectId} Supported={Supported}",
                        request.ProjectId, result.Supported);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ProjectFingerprintRequested mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.ProjectFingerprintQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ProjectFingerprintQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
