using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Api.Messaging;

/// <summary>
/// QODR-0069 — `windowsagent.heartbeat` kuyruğunu tüketir ve tek
/// satırlık `WindowsAgentStatus` kaydını upsert eder. Agent Api'ye
/// doğrudan HTTP ile konuşmadığından (yalnızca RabbitMQ üzerinden —
/// QODR-0057 mimari kararı), Api'nin Agent'ın bağlı olup olmadığını
/// bilmesinin tek yolu budur.
/// </summary>
public class WindowsAgentHeartbeatConsumer(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<WindowsAgentHeartbeatConsumer> logger) : BackgroundService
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
            queue: RabbitMqOptions.WindowsAgentHeartbeatQueue,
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
                using var activity = Correlation.StartConsume(Qodrion.Api.Observability.QodrionMetrics.Source, "agent.heartbeat.consume", ea.BasicProperties, RabbitMqOptions.WindowsAgentHeartbeatQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<WindowsAgentHeartbeat>(json);
                if (message is not null)
                {
                    await HandleAsync(message, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "WindowsAgentHeartbeat mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.WindowsAgentHeartbeatQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.WindowsAgentHeartbeatQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(WindowsAgentHeartbeat message, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        await HandleMessageAsync(db, message, cancellationToken);
    }

    public static async Task HandleMessageAsync(QodrionDbContext db, WindowsAgentHeartbeat message, CancellationToken cancellationToken)
    {
        var status = await db.WindowsAgentStatuses.FirstOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            status = new WindowsAgentStatus { Id = Guid.NewGuid() };
            db.WindowsAgentStatuses.Add(status);
        }

        status.LastHeartbeatAtUtc = message.SentAtUtc;
        await db.SaveChangesAsync(cancellationToken);
    }
}
