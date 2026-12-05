using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qodrion.Api.Data;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Api.Messaging;

/// <summary>
/// Worker'ın ürettiği fingerprint sonucunu (project.fingerprint.completed
/// kuyruğu) tüketip Project.TechStackJson alanını günceller. RabbitMQ
/// erişilemiyorsa uygulamayı çökertmez; süresiz backoff ile tekrar dener
/// (bu davranış test ortamında RabbitMQ olmadan da host'un ayakta
/// kalabilmesi için kritiktir).
/// </summary>
public class ProjectFingerprintResultConsumer(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ProjectFingerprintResultConsumer> logger) : BackgroundService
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
                using var activity = Correlation.StartConsume(Qodrion.Api.Observability.QodrionMetrics.Source, "fingerprint.result.consume", ea.BasicProperties, RabbitMqOptions.ProjectFingerprintCompletedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<ProjectFingerprintCompleted>(json);
                if (message is not null)
                {
                    await HandleAsync(message, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ProjectFingerprintCompleted mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.ProjectFingerprintCompletedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ProjectFingerprintCompletedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        // Kanal açık kaldığı sürece bekle; iptal edildiğinde using bloklarıyla temizlenir.
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(ProjectFingerprintCompleted message, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = await db.Projects.FindAsync([message.ProjectId], cancellationToken);
        if (project is null)
        {
            logger.LogWarning("ProjectFingerprintCompleted: proje bulunamadı (ProjectId={ProjectId}).", message.ProjectId);
            return;
        }

        project.TechStackJson = message.Supported
            ? message.TechStackJson
            : JsonSerializer.Serialize(new { supported = false, reason = message.Reason });

        await db.SaveChangesAsync(cancellationToken);
    }
}
