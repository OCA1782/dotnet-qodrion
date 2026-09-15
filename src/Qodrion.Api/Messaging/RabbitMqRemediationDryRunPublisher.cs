using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Qodrion.Api.Messaging;

public class RabbitMqRemediationDryRunPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqRemediationDryRunPublisher> logger) : IRemediationDryRunPublisher
{
    private readonly RabbitMqOptions _options = options.Value;

    public async Task PublishAsync(RemediationDryRunRequested message, CancellationToken cancellationToken = default)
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
                queue: RabbitMqOptions.RemediationDryRunRequestedQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: cancellationToken);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: RabbitMqOptions.RemediationDryRunRequestedQueue,
                body: body,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "RemediationDryRunRequested mesajı yayınlanamadı (PatchRunId={PatchRunId}). RabbitMQ erişilemiyor olabilir.",
                message.PatchRunId);
        }
    }
}
