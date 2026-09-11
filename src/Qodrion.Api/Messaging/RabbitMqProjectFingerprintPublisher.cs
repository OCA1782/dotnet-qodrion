using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Qodrion.Api.Messaging;

public class RabbitMqProjectFingerprintPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqProjectFingerprintPublisher> logger) : IProjectFingerprintPublisher
{
    private readonly RabbitMqOptions _options = options.Value;

    public async Task PublishAsync(ProjectFingerprintRequested message, CancellationToken cancellationToken = default)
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
                queue: RabbitMqOptions.ProjectFingerprintQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: cancellationToken);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: RabbitMqOptions.ProjectFingerprintQueue,
                body: body,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            // Fingerprint best-effort'tur: RabbitMQ erişilemezse proje oluşturma
            // akışı bloklanmaz. tech_stack_json null kalır; kullanıcı ileride
            // retry akışıyla (henüz yok, roadmap) tekrar tetikleyebilir.
            logger.LogWarning(ex,
                "ProjectFingerprintRequested mesajı yayınlanamadı (ProjectId={ProjectId}). RabbitMQ erişilemiyor olabilir.",
                message.ProjectId);
        }
    }
}
