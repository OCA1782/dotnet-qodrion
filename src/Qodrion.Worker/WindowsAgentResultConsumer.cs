using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Messaging;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Worker;

/// <summary>
/// windowsagent.build.completed kuyruğunu tüketir. Worker'ın DB erişimi
/// yoktur (QODR-0008 sınırı) — bu yüzden bu consumer, MVP/smoke-test
/// kapsamında sonucu yalnızca loglar (yapılandırılmış log kaydı,
/// `ScanRunId`/`Status`/`ErrorCount` alanlarıyla). `ScanRun`/`Finding`
/// veri modeline entegrasyon (ör. Api'ye ayrı bir mesajla iletme, yeni
/// bir tabloya yazma) bilinçli olarak Faz 2'ye bırakıldı — bu görevin
/// (QODR-0057) kabul kriterleri, Agent'ın gerçekten derleyip doğru
/// sonucu bildirmesini ve ana static analiz akışının Agent'sız
/// durumda etkilenmemesini gerektiriyor; DB persist bir MVP zorunluluğu
/// değil.
/// </summary>
public class WindowsAgentResultConsumer(IOptions<RabbitMqOptions> options, ILogger<WindowsAgentResultConsumer> logger) : BackgroundService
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
                using var activity = Correlation.StartConsume(WorkerTelemetry.Source, "agent.result.consume", ea.BasicProperties, RabbitMqOptions.WindowsAgentBuildCompletedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<WindowsAgentBuildCompleted>(json);
                if (message is not null)
                {
                    WorkerTelemetry.AgentResults.Add(1, new KeyValuePair<string, object?>("status", message.Status));
                    HandleMessage(logger, message);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "WindowsAgentBuildCompleted mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.WindowsAgentBuildCompletedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.WindowsAgentBuildCompletedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// Asıl işleme mantığı — RabbitMQ/DI'dan bağımsız, doğrudan test
    /// edilebilir statik metot (mevcut consumer'larla aynı desen).
    /// </summary>
    public static void HandleMessage(ILogger logger, WindowsAgentBuildCompleted message)
    {
        logger.LogInformation(
            "Windows Agent build sonucu alındı: ScanRunId={ScanRunId} Status={Status} ErrorCount={ErrorCount}",
            message.ScanRunId, message.Status, message.ErrorCount);
    }
}
