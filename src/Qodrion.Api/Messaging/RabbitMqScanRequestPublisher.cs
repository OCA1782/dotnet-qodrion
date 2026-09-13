using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Qodrion.Api.Messaging;

public class RabbitMqScanRequestPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqScanRequestPublisher> logger) : IScanRequestPublisher
{
    private readonly RabbitMqOptions _options = options.Value;

    public async Task PublishAsync(ScanRequested message, CancellationToken cancellationToken = default)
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
                queue: RabbitMqOptions.ScanRequestedQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: cancellationToken);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: RabbitMqOptions.ScanRequestedQueue,
                body: body,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "ScanRequested mesajı yayınlanamadı (ScanRunId={ScanRunId}). RabbitMQ erişilemiyor olabilir.",
                message.ScanRunId);
        }
    }
}
