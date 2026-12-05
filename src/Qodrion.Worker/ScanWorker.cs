using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.BuildTest;
using Qodrion.Worker.Evidence;
using Qodrion.Worker.Git;
using Qodrion.Worker.Isolation;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Orchestration;
using Qodrion.Messaging;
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
    IGitCloneExecutor gitCloneExecutor,
    IBuildTestRunner buildTestRunner,
    IAnalyzerExecutor analyzerExecutor,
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
                using var correlationScope = Correlation.BeginScope(logger, ea.BasicProperties);
                using var activity = Correlation.StartConsume(WorkerTelemetry.Source, "scan.process", ea.BasicProperties, RabbitMqOptions.ScanRequestedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<ScanRequested>(json);
                if (request is not null)
                {
                    var scanStopwatch = System.Diagnostics.Stopwatch.StartNew();
                    activity?.SetTag("qodrion.scan_run_id", request.ScanRunId);
                    // QODR-0151 — GitUrl verilmişse, taramadan önce repoyu geçici
                    // bir klasöre clone edip `effectiveRequest.Path`'i o klasöre
                    // çeviriyoruz; `RunScanAsync`'in kendisi DEĞİŞMİYOR (hâlâ
                    // yalnızca bir `Path` görüyor, nereden geldiğini bilmiyor).
                    // Clone başarısız olursa, mesajı nack'leyip ScanRun'ı
                    // sonsuza kadar "Queued" bırakmak yerine, normal timeout
                    // akışıyla simetrik olarak "Failed" + Reason ile düzgün bir
                    // ScanCompleted yayınlıyoruz.
                    string? tempCloneDir = null;
                    var effectiveRequest = request;
                    ScanOrchestrationResult? cloneFailureResult = null;

                    if (!string.IsNullOrEmpty(request.GitUrl))
                    {
                        try
                        {
                            var cloneTimeoutSeconds = Math.Min(request.TimeoutSeconds ?? 300, 120);
                            tempCloneDir = await gitCloneExecutor.CloneAsync(
                                request.GitUrl, request.GitRef, TimeSpan.FromSeconds(cloneTimeoutSeconds), stoppingToken);
                            var remainingTimeout = request.TimeoutSeconds is { } total
                                ? Math.Max(1, total - cloneTimeoutSeconds)
                                : (int?)null;
                            effectiveRequest = request with { Path = tempCloneDir, TimeoutSeconds = remainingTimeout };
                        }
                        catch (GitCloneException ex)
                        {
                            logger.LogWarning(
                                "Git clone başarısız oldu: ScanRunId={ScanRunId} Reason={Reason}", request.ScanRunId, ex.Message);
                            cloneFailureResult = new ScanOrchestrationResult(false, ex.Message, null, [], []);
                        }
                    }

                    try
                    {
                        var execution = cloneFailureResult is not null
                            ? new ScanExecutionResult(cloneFailureResult, FileHashes: null, SkippedFiles: [])
                            : await RunScanAsync(_analyzers, effectiveRequest, stoppingToken, analyzerExecutor);
                        var result = execution.Orchestration;
                        var status = DetermineStatus(result);
                        // QODR-0178 — metrikler (düşük kardinalite) ve span etiketleri.
                        WorkerTelemetry.ScansProcessed.Add(1, new KeyValuePair<string, object?>("status", status));
                        WorkerTelemetry.ScanFindings.Record(result.Findings.Count);
                        foreach (var failure in result.Failures ?? [])
                        {
                            WorkerTelemetry.AnalyzerFailures.Add(1,
                                new KeyValuePair<string, object?>("analyzer", failure.Analyzer), new KeyValuePair<string, object?>("kind", failure.Kind));
                        }

                        activity?.SetTag("qodrion.scan_status", status);
                        activity?.SetTag("qodrion.finding_count", result.Findings.Count);
                        // QODR-0171 — clone silinmeden ÖNCE kaynağın Git kimliği (commit/dal); best-effort, scan'i etkilemez.
                        var identity = cloneFailureResult is null
                            ? await GitRepositoryInfo.TryGetAsync(effectiveRequest.Path, TimeSpan.FromSeconds(10), stoppingToken)
                            : new RepositoryIdentity(null, null);

                        // QODR-0173 — risk/gate sinyalleri: bağımlılık grafı (Blast Radius) her taramada; build/test yalnızca istenirse.
                        var signals = cloneFailureResult is null && result.Supported
                            ? await ComputeSignalsAsync(effectiveRequest, workDirIsDisposable: tempCloneDir is not null, stoppingToken)
                            : null;

                        var findings = result.Findings.Select(f => new ScanFindingMessage(
                            f.RuleId, f.Title, f.Category.ToString(), f.Severity.ToString(), f.Confidence.ToString(),
                            f.FilePath, f.LineStart, f.LineEnd, f.EvidenceType, f.EvidenceHash,
                            f.AnalyzerName, f.AnalyzerVersion, f.RemediationHint,
                            // QODR-0170 — AST dilimi (redakte, ≤500 karakter); sır bulgularında null. Klon silinmeden ÖNCE okunur.
                            CodeSliceExtractor.Extract(f.FilePath, f.RuleId, f.LineStart, f.LineEnd))).ToList();

                        if (signals?.BuildTest is { } buildSignal)
                        {
                            WorkerTelemetry.BuildTests.Add(1, new KeyValuePair<string, object?>("outcome", buildSignal.Outcome));
                        }

                        var completed = new ScanCompleted(
                            request.ScanRunId,
                            request.ProjectId,
                            status,
                            result.Reason ?? SummarizeFailures(result),
                            result.TechStack is null ? null : JsonSerializer.Serialize(result.TechStack),
                            findings,
                            execution.FileHashes is null ? null : JsonSerializer.Serialize(execution.FileHashes),
                            execution.SkippedFiles,
                            identity.CommitSha,
                            identity.Branch,
                            signals);

                        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(completed));
                        await channel.BasicPublishAsync(
                            exchange: string.Empty,
                            routingKey: RabbitMqOptions.ScanCompletedQueue,
                            mandatory: false,
                            basicProperties: Correlation.PublishProperties(),
                            body: body,
                            cancellationToken: stoppingToken);

                        logger.LogInformation(
                            "Scan tamamlandı: ScanRunId={ScanRunId} Status={Status} FindingCount={FindingCount}",
                            request.ScanRunId, status, findings.Count);
                        WorkerTelemetry.ScanDurationSeconds.Record(scanStopwatch.Elapsed.TotalSeconds, new KeyValuePair<string, object?>("status", status));

                        // QODR-0151 — Git-kaynaklı taramalarda Windows Agent build
                        // talebini TETİKLEMİYORUZ: o talep harici bir Agent
                        // tarafından asenkron olarak işlenir, ama geçici clone
                        // klasörü bu bloğun `finally`'sinde hemen siliniyor —
                        // Agent'ın kullanacağı bir yol artık var olmayacaktı.
                        if (cloneFailureResult is null && request.GitUrl is null)
                        {
                            await TryTriggerWindowsAgentAsync(effectiveRequest, stoppingToken);
                        }
                    }
                    finally
                    {
                        if (tempCloneDir is not null)
                        {
                            try
                            {
                                Directory.Delete(tempCloneDir, recursive: true);
                            }
                            catch (Exception ex)
                            {
                                logger.LogWarning(ex, "Geçici clone klasörü silinemedi: ScanRunId={ScanRunId}", request.ScanRunId);
                            }
                        }
                    }
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ScanRequested mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.ScanRequestedQueue, ea, ex, logger, stoppingToken);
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
    /// QODR-0173 — Blast Radius için proje bağımlılık grafı (hızlı, her taramada) ve istenmişse build/test sonucu. Hata scan'i ASLA
    /// düşürmez: bağımlılık grafı hesaplanamazsa sinyal boş kalır (API eski yaklaşıklığa düşer); build/test altyapı hatası "NotRun" olur.
    /// </summary>
    public async Task<ScanSignals> ComputeSignalsAsync(ScanRequested request, bool workDirIsDisposable, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProjectImpactMessage>? impacts = null;
        try
        {
            impacts = ProjectDependencyGraph.Build(request.Path, request.IgnoreRules)
                .Select(i => new ProjectImpactMessage(i.ProjectDir, i.ProjectName, i.Dependents, i.TotalProjects))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Bağımlılık grafı oluşturulamadı: ScanRunId={ScanRunId}", request.ScanRunId);
        }

        BuildTestMessage? buildTest = null;
        if (request.BuildTestEnabled)
        {
            BuildTestResult result;
            try
            {
                result = await buildTestRunner.RunAsync(request.Path, request.IgnoreRules, workDirIsDisposable, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Build/Test çalıştırılamadı: ScanRunId={ScanRunId}", request.ScanRunId);
                result = BuildTestResult.NotRun("Build/Test altyapı hatası nedeniyle çalıştırılamadı.");
            }

            buildTest = new BuildTestMessage(
                result.Outcome, result.BuildErrors, result.BuildWarnings,
                result.Tests?.Total, result.Tests?.Passed, result.Tests?.Failed, result.Tests?.Skipped,
                result.LineCoveragePercent, result.Reason, result.OutputTail);
        }

        return new ScanSignals(impacts, buildTest);
    }

    /// <summary>
    /// QODR-0056 — RabbitMQ/DI'dan bağımsız, doğrudan test edilebilir statik
    /// metot: bir analyzer başarısız olduğunda (ama en az biri hayatta
    /// kaldığında) `PartialCompleted`, hiçbiri desteklenmediğinde `Failed`,
    /// aksi halde `Completed` döner.
    /// </summary>
    /// <summary>
    /// QODR-0168 — kısmi başarısızlıkta (PartialCompleted) kullanıcıya hangi analyzer'ın neden düştüğünü söyler (yalnızca ad + tür + kısa neden;
    /// yol/yığın izi yok). Arıza yoksa null.
    /// </summary>
    public static string? SummarizeFailures(ScanOrchestrationResult result)
    {
        if (!result.HasPartialFailure)
        {
            return null;
        }

        var details = result.Failures is { Count: > 0 }
            ? result.Failures.Select(f => $"{f.Analyzer} ({f.Kind})")
            : result.FailedAnalyzers;
        return "Başarısız analyzer: " + string.Join(", ", details) + ".";
    }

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
    ///
    /// QODR-0117 — dosya içerik hash'leri HER zaman (incremental istenmiş
    /// olsun ya da olmasın) hesaplanır ve dönülür (bir sonraki scan'in
    /// referans noktası); `request.PreviousFileHashes` verilmişse bunlarla
    /// karşılaştırılıp değişen dosyalar `ScanOrchestrator`'a `changedFiles`
    /// olarak geçirilir, değişmeyenler `SkippedFiles` olarak raporlanır.
    /// </summary>
    public static async Task<ScanExecutionResult> RunScanAsync(
        IReadOnlyList<IAnalyzer> analyzers, ScanRequested request, CancellationToken stoppingToken, IAnalyzerExecutor? executor = null)
    {
        var effectiveAnalyzers = FilterAnalyzers(analyzers, request.EnabledAnalyzers);

        // QODR-0167 — Differential Scan Lite: Git working copy ↔ HEAD. Yalnızca değişen/izlenmeyen dosyalar file-local analyzer'lardan
        // geçer; proje-geneli analyzer'lar (CI/CD, test keşfi…) ChangedFiles'tan etkilenmez ve tam çalışır ("ilişkili kurallar").
        // Differential tarama dosya-hash REFERANS NOKTASI olmaz (FileHashes=null): tam taranmamış dosyaları "taranmış" gösterip
        // sonraki Incremental taramayı yanıltmasın. Git yoksa/depo değilse Failed (sessiz Full'a düşülmez).
        var isDifferential = string.Equals(request.ScanMode, "Differential", StringComparison.OrdinalIgnoreCase);
        if (isDifferential)
        {
            HashSet<string> differentialChanged;
            try
            {
                var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(request.Path, TimeSpan.FromSeconds(60), stoppingToken);
                differentialChanged = GitWorkingCopyDiff.ResolveChangedFiles(request.Path, request.IgnoreRules, relative);
            }
            catch (GitDiffException ex)
            {
                return new ScanExecutionResult(new ScanOrchestrationResult(false, ex.Message, null, [], []), FileHashes: null, SkippedFiles: []);
            }

            var differentialResult = await ScanOrchestrator.RunAsync(
                request.Path, request.IgnoreRules, FilterAnalyzers(analyzers, request.EnabledAnalyzers), differentialChanged, stoppingToken, executor);
            return new ScanExecutionResult(differentialResult, FileHashes: null, SkippedFiles: []);
        }

        var currentFileHashes = FileHashCalculator.Compute(request.Path, request.IgnoreRules);
        HashSet<string>? changedFiles = request.PreviousFileHashes is { Count: > 0 } previousHashes
            ? FileHashCalculator.DiffChanged(currentFileHashes, previousHashes)
            : null;

        ScanOrchestrationResult result;
        try
        {
            if (request.TimeoutSeconds is not { } timeoutSeconds)
            {
                result = await ScanOrchestrator.RunAsync(
                    request.Path, request.IgnoreRules, effectiveAnalyzers, changedFiles, stoppingToken, executor);
            }
            else
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                result = await ScanOrchestrator.RunAsync(
                    request.Path, request.IgnoreRules, effectiveAnalyzers, changedFiles, timeoutCts.Token, executor);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            return new ScanExecutionResult(
                new ScanOrchestrationResult(false, $"Scan {request.TimeoutSeconds} saniye zaman aşımına uğradı.", null, [], []),
                FileHashes: null,
                SkippedFiles: []);
        }

        if (!result.Supported)
        {
            return new ScanExecutionResult(result, FileHashes: null, SkippedFiles: []);
        }

        var skippedFiles = changedFiles is null
            ? []
            : currentFileHashes.Keys.Where(f => !changedFiles.Contains(f)).ToList();

        return new ScanExecutionResult(result, currentFileHashes, skippedFiles);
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

/// <summary>
/// QODR-0117 — `ScanWorker.RunScanAsync`'in dönüş tipi: analyzer sonucuna
/// (`Orchestration`) ek olarak, bir sonraki scan'in incremental
/// isteyebilmesi için bu scan'de hesaplanan dosya hash haritasını
/// (`FileHashes`, taranamayan projelerde `null`) ve bu scan'de
/// değişmediği için file-local analyzer'ların yeniden işlemediği
/// dosyaları (`SkippedFiles`) taşır.
/// </summary>
public record ScanExecutionResult(
    ScanOrchestrationResult Orchestration,
    IReadOnlyDictionary<string, string>? FileHashes,
    IReadOnlyList<string> SkippedFiles);
