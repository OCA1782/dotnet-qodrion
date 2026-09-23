using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Orchestration;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Worker;

/// <summary>
/// project.scan.requested kuyruğunu tüketir, ScanOrchestrator ile tam
/// taramayı çalıştırır, sonucu project.scan.completed kuyruğuna yayınlar.
/// Qodrion.Worker (fingerprint) ve Qodrion.Api.Messaging.ScanResultConsumer
/// ile simetrik tasarım: RabbitMQ erişilemiyorsa süresiz backoff ile
/// tekrar dener, process çökmez.
///
/// QODR-0057: .NET Framework 4.6.2-4.8.1 ("Supported-but-legacy")
/// tespit edilirse, Windows Agent'a best-effort bir build talebi
/// yayınlar (Agent bağlı değilse/yanıt vermezse bu ana scan akışını
/// hiçbir şekilde etkilemez/bloklamaz — "varsa denenir" ilkesi).
/// </summary>
public class ScanWorker(
    IOptions<RabbitMqOptions> options,
    IOptions<CveLookupOptions> cveLookupOptions,
    IOsvVulnerabilityClient osvVulnerabilityClient,
    IWindowsAgentBuildPublisher windowsAgentBuildPublisher,
    ILogger<ScanWorker> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;

    // QODR-0112 — `CveLookupOptions.Enabled` (varsayılan kapalı) etkinse,
    // `ScanOrchestrator.DefaultAnalyzers`'ın bir kopyasında
    // `NuGetDependencyAnalyzer`'ı canlı OSV.dev sorgusu yapan yapılandırılmış
    // bir örnekle değiştirir; kapalıyken `DefaultAnalyzers` birebir kullanılır.
    private readonly IReadOnlyList<IAnalyzer> _analyzers = cveLookupOptions.Value.Enabled
        ? ScanOrchestrator.DefaultAnalyzers
            .Select(a => a is NuGetDependencyAnalyzer
                ? new NuGetDependencyAnalyzer(enableLiveLookup: true, osvVulnerabilityClient)
                : a)
            .ToList()
        : ScanOrchestrator.DefaultAnalyzers;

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
            queue: RabbitMqOptions.ScanRequestedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqOptions.ScanCompletedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<ScanRequested>(json);
                if (request is not null)
                {
                    var result = await RunScanAsync(_analyzers, request, stoppingToken);
                    var status = DetermineStatus(result);

                    var findings = result.Findings.Select(f => new ScanFindingMessage(
                        f.RuleId, f.Title, f.Category.ToString(), f.Severity.ToString(), f.Confidence.ToString(),
                        f.FilePath, f.LineStart, f.LineEnd, f.EvidenceType, f.EvidenceHash,
                        f.AnalyzerName, f.AnalyzerVersion, f.RemediationHint)).ToList();

                    var completed = new ScanCompleted(
                        request.ScanRunId,
                        request.ProjectId,
                        status,
                        result.Reason,
                        result.TechStack is null ? null : JsonSerializer.Serialize(result.TechStack),
                        findings);

                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: RabbitMqOptions.ScanCompletedQueue,
                        body: body,
                        cancellationToken: stoppingToken);

                    logger.LogInformation(
                        "Scan tamamlandı: ScanRunId={ScanRunId} Status={Status} FindingCount={FindingCount}",
                        request.ScanRunId, status, findings.Count);

                    await TryTriggerWindowsAgentAsync(request, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ScanRequested mesajı işlenemedi.");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ScanRequestedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// QODR-0056 — RabbitMQ/DI'dan bağımsız, doğrudan test edilebilir statik
    /// metot: bir analyzer başarısız olduğunda (ama en az biri hayatta
    /// kaldığında) `PartialCompleted`, hiçbiri desteklenmediğinde `Failed`,
    /// aksi halde `Completed` döner.
    /// </summary>
    public static string DetermineStatus(ScanOrchestrationResult result) =>
        !result.Supported
            ? "Failed"
            : result.HasPartialFailure
                ? "PartialCompleted"
                : "Completed";

    /// <summary>
    /// QODR-0115 — RabbitMQ/DI'dan bağımsız, doğrudan test edilebilir statik
    /// metot. `request.EnabledAnalyzers` verilmişse (isim eşleşmesi, büyük/
    /// küçük harf duyarsız) çalışacak analyzer'ları filtreler; boş/null ise
    /// tümü çalışır. `request.TimeoutSeconds` verilmişse `stoppingToken`'a
    /// bağlı bir zaman aşımı uygulanır — aşılırsa (host'un kendi kapanışı
    /// DEĞİL) `Supported=false` + açıklayıcı `Reason` ile "Failed" sonucu
    /// döner (yeni bir `ScanStatus` değeri eklenmeden mevcut akışa düşer).
    /// </summary>
    public static async Task<ScanOrchestrationResult> RunScanAsync(
        IReadOnlyList<IAnalyzer> analyzers, ScanRequested request, CancellationToken stoppingToken)
    {
        var effectiveAnalyzers = FilterAnalyzers(analyzers, request.EnabledAnalyzers);

        if (request.TimeoutSeconds is not { } timeoutSeconds)
        {
            return await ScanOrchestrator.RunAsync(request.Path, request.IgnoreRules, effectiveAnalyzers, cancellationToken: stoppingToken);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            return await ScanOrchestrator.RunAsync(request.Path, request.IgnoreRules, effectiveAnalyzers, cancellationToken: timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            return new ScanOrchestrationResult(false, $"Scan {timeoutSeconds} saniye zaman aşımına uğradı.", null, [], []);
        }
    }

    private static IReadOnlyList<IAnalyzer> FilterAnalyzers(IReadOnlyList<IAnalyzer> analyzers, IReadOnlyList<string>? enabledNames)
    {
        if (enabledNames is null || enabledNames.Count == 0)
        {
            return analyzers;
        }

        var nameSet = enabledNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return analyzers.Where(a => nameSet.Contains(a.Name)).ToList();
    }

    /// <summary>
    /// QODR-0057 — eligibility kontrolü + yayın best-effort'tur: burada
    /// atılan HERHANGİ bir exception (bozuk .csproj, dosya sistemi hatası,
    /// RabbitMQ erişilemezliği vb.) yutulur ve loglanır — ana scan akışı
    /// (yukarıdaki ScanCompleted yayını) bu noktadan önce zaten tamamlanmış
    /// olduğundan hiçbir şekilde etkilenmez.
    /// </summary>
    private async Task TryTriggerWindowsAgentAsync(ScanRequested request, CancellationToken cancellationToken)
    {
        try
        {
            if (LegacyDotNetAnalyzer.HasSupportedButLegacyFramework(request.Path, request.IgnoreRules))
            {
                await windowsAgentBuildPublisher.PublishAsync(
                    new WindowsAgentBuildRequested(request.ScanRunId, request.Path), cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Windows Agent build talebi değerlendirilirken/yayınlanırken hata oluştu (ScanRunId={ScanRunId}); " +
                "ana scan akışı etkilenmedi.", request.ScanRunId);
        }
    }
}
