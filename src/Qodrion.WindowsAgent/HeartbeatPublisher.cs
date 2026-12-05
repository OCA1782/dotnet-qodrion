using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.WindowsAgent.Messaging;
using RabbitMQ.Client;

namespace Qodrion.WindowsAgent;

/// <summary>
/// QODR-0069 — Api'nin Agent'ın bağlı olup olmadığını bilebilmesi için
/// 30 saniyede bir `windowsagent.heartbeat` kuyruğuna bir sinyal
/// yayınlar. Her yayında yeni bir bağlantı açılıp kapatılır (kalıcı bir
/// bağlantıyı canlı tutmaya çalışmaktansa, düşük frekanslı bir sinyal
/// için daha basit ve dayanıklı); `WindowsAgentWorker`'daki backoff
/// deseniyle tutarlı şekilde RabbitMQ erişilemediğinde process çökmez.
/// </summary>
public class HeartbeatPublisher(IOptions<RabbitMqOptions> options, ILogger<HeartbeatPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Heartbeat yayınlanamadı; {Interval} sonra tekrar denenecek.", Interval);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PublishOnceAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.Username,
            Password = _options.Password,
        };

        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.WindowsAgentHeartbeatQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        var message = new WindowsAgentHeartbeat(DateTime.UtcNow);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: RabbitMqOptions.WindowsAgentHeartbeatQueue,
            body: body,
            cancellationToken: cancellationToken);

        AgentTelemetry.Heartbeats.Add(1);
        logger.LogDebug("Heartbeat yayınlandı: {SentAtUtc}", message.SentAtUtc);
    }
}
