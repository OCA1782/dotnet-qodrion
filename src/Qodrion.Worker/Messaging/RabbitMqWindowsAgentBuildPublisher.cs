using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Qodrion.Worker.Messaging;

public class RabbitMqWindowsAgentBuildPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqWindowsAgentBuildPublisher> logger) : IWindowsAgentBuildPublisher
{
    private readonly RabbitMqOptions _options = options.Value;

    public async Task PublishAsync(WindowsAgentBuildRequested message, CancellationToken cancellationToken = default)
    {
        try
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
                queue: RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: cancellationToken);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                mandatory: false,
                basicProperties: Qodrion.Messaging.Correlation.PublishProperties(),
                body: body,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "WindowsAgentBuildRequested mesajı yayınlanamadı (ScanRunId={ScanRunId}). RabbitMQ erişilemiyor olabilir " +
                "veya hiçbir Windows Agent bağlı değil — bu best-effort bir yayındır, ana scan akışı etkilenmez.",
                message.ScanRunId);
        }
    }
}
