using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Messaging;
using RabbitMQ.Client;

namespace Qodrion.Api.Messaging;

/// <summary>
/// QODR-0161 — mesajlaşma sağlığının yöneticiye görünür olması: bekleyen/vazgeçilmiş outbox satırları ve
/// dead-letter kuyruklarındaki mesaj sayıları. (Sessiz kayıp sınıfını görünür kılar.)
/// </summary>
public static class MessagingOpsEndpoints
{
    private static readonly string[] SourceQueues =
    [
        RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue,
        RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue,
        RabbitMqOptions.RemediationDryRunRequestedQueue, RabbitMqOptions.RemediationDryRunCompletedQueue,
        RabbitMqOptions.WindowsAgentHeartbeatQueue,
    ];

    public static void MapMessagingOpsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/ops/messaging", async (QodrionDbContext db, IOptions<RabbitMqOptions> rabbit, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var pending = await db.OutboxMessages.CountAsync(m => m.AbandonedAtUtc == null, cancellationToken);
            var abandoned = await db.OutboxMessages.CountAsync(m => m.AbandonedAtUtc != null, cancellationToken);
            var oldest = await db.OutboxMessages.Where(m => m.AbandonedAtUtc == null)
                .OrderBy(m => m.CreatedAtUtc).Select(m => (DateTime?)m.CreatedAtUtc).FirstOrDefaultAsync(cancellationToken);

            var deadLetters = new List<DeadLetterCount>();
            var brokerReachable = true;
            try
            {
                var options = rabbit.Value;
                var factory = new ConnectionFactory { HostName = options.Host, Port = options.Port, UserName = options.Username, Password = options.Password };
                await using var connection = await factory.CreateConnectionAsync(cancellationToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
                foreach (var queue in SourceQueues)
                {
                    var declared = await channel.QueueDeclareAsync(DeadLetter.QueueFor(queue), durable: true, exclusive: false, autoDelete: false,
                        cancellationToken: cancellationToken);
                    deadLetters.Add(new DeadLetterCount(declared.QueueName, declared.MessageCount));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                brokerReachable = false;
            }

            return Results.Ok(new MessagingStatusResponse(
                new OutboxStatus(pending, abandoned, oldest is null ? null : (int)(now - oldest.Value).TotalSeconds),
                brokerReachable, deadLetters));
        }).RequireAuthorization(Policies.AdminOnly);
    }
}

public record DeadLetterCount(string Queue, uint Count);

public record OutboxStatus(int Pending, int Abandoned, int? OldestPendingAgeSeconds);

public record MessagingStatusResponse(OutboxStatus Outbox, bool BrokerReachable, IReadOnlyList<DeadLetterCount> DeadLetters);
