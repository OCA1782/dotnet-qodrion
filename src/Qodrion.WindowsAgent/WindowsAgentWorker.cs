using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.WindowsAgent.Messaging;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.WindowsAgent;

/// <summary>
/// windowsagent.build.requested kuyruğunu tüketir, `BuildRunner` ile
/// gerçek bir `dotnet build` smoke-test'i çalıştırır, sonucu
/// windowsagent.build.completed kuyruğuna yayınlar. `Qodrion.Worker`'daki
/// consumer'larla aynı dayanıklılık deseni: RabbitMQ erişilemiyorsa
/// süresiz backoff ile tekrar dener, process çökmez.
/// </summary>
public class WindowsAgentWorker(IOptions<RabbitMqOptions> options, ILogger<WindowsAgentWorker> logger) : BackgroundService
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
            queue: RabbitMqOptions.WindowsAgentBuildRequestedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.WindowsAgentBuildCompletedQueue,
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
                using var activity = Correlation.StartConsume(AgentTelemetry.Source, "agent.build", ea.BasicProperties, RabbitMqOptions.WindowsAgentBuildRequestedQueue);
                var buildStopwatch = System.Diagnostics.Stopwatch.StartNew();
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<WindowsAgentBuildRequested>(json);
                if (request is not null)
                {
                    var buildResult = await BuildRunner.RunAsync(request.ProjectPath, stoppingToken);
                    var completed = new WindowsAgentBuildCompleted(
                        request.ScanRunId, buildResult.Status, buildResult.ErrorCount, buildResult.DiagnosticsSummary);

                    AgentTelemetry.Builds.Add(1, new KeyValuePair<string, object?>("status", buildResult.Status));
                    AgentTelemetry.BuildDurationSeconds.Record(buildStopwatch.Elapsed.TotalSeconds, new KeyValuePair<string, object?>("status", buildResult.Status));
                    activity?.SetTag("qodrion.scan_run_id", request.ScanRunId);

                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: RabbitMqOptions.WindowsAgentBuildCompletedQueue,
                        mandatory: false,
                        basicProperties: Correlation.PublishProperties(),
                        body: body,
                        cancellationToken: stoppingToken);

                    logger.LogInformation(
                        "Windows Agent build tamamlandı: ScanRunId={ScanRunId} Status={Status} ErrorCount={ErrorCount}",
                        request.ScanRunId, buildResult.Status, buildResult.ErrorCount);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "WindowsAgentBuildRequested mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.WindowsAgentBuildRequestedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.WindowsAgentBuildRequestedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
