using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Qodrion.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Api.Messaging;

/// <summary>
/// Worker'ın ürettiği scan sonucunu (project.scan.completed kuyruğu)
/// tüketip ScanRun.Status'u ve Finding kayıtlarını günceller. Tasarım
/// ProjectFingerprintResultConsumer ile simetriktir (bkz. o sınıf).
/// </summary>
public class ScanResultConsumer(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ScanResultConsumer> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;

    // QODR-0117 — bu analyzer'ların bulguları, dosya değişmediği sürece
    // aynen carry-forward edilebilir (Worker tarafında `AnalyzerContext.ChangedFiles`
    // ile filtrelenen file-local analyzer'larla birebir eşleşir; bkz. o
    // dosyaların QODR-0117 yorumları). `NuGetDependencyAnalyzer` (canlı OSV.dev
    // sorgusu zamanla değişebilir) ve `TestDiscoveryAnalyzer` (çapraz-dosya)
    // kasıtlı olarak dışarıda — onlar HER scan'de tam çalışır, her zaman taze.
    private static readonly HashSet<string> IncrementalCapableAnalyzerNames =
    [
        "GitleaksSecretScanner",
        "ConfigSecurityAnalyzer",
        "DockerfileAnalyzer",
        "LegacyDotNetAnalyzer",
        "SecurityAnalyzer",
        "RoslynArchitectureAnalyzer",
        // QODR-0121 — MaintainabilityAnalyzer tamamen file-local (bkz. o
        // dosyanın ChangedFiles filtresi); CiCdAnalyzer BİLEREK dışarıda —
        // whole-project (CI dosyalarının tamamı birlikte değerlendirilir,
        // TestDiscoveryAnalyzer/NuGetDependencyAnalyzer gibi her zaman taze).
        "MaintainabilityAnalyzer",
    ];

    // QODR-0117 — RoslynArchitectureAnalyzer'ın ürettiği QD-DOTNET-ARCH-005
    // (circular reference), o analyzer'ın file-local KISMI değil; her
    // scan'de TÜM .csproj dosyalarını tarayan whole-project bir kontrolden
    // gelir ve ChangedFiles'tan etkilenmez — bu yüzden her zaman taze
    // üretilir ve carry-forward'a asla dahil edilmemelidir (mükerrer önlenir).
    private static readonly HashSet<string> AlwaysFreshRuleIds = ["QD-DOTNET-ARCH-005"];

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
                using var activity = Correlation.StartConsume(Qodrion.Api.Observability.QodrionMetrics.Source, "scan.result.consume", ea.BasicProperties, RabbitMqOptions.ScanCompletedQueue);
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<ScanCompleted>(json);
                if (message is not null)
                {
                    await HandleAsync(message, stoppingToken);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ScanCompleted mesajı işlenemedi.");
                await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.ScanCompletedQueue, ea, ex, logger, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqOptions.ScanCompletedQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(ScanCompleted message, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        await HandleMessageAsync(db, audit, logger, message, cancellationToken);
        // QODR-0178 — zincirin son halkası: API tarafı sonucu işledi (korelasyon scope'u içinde; log aramasıyla istekle birleştirilir).
        logger.LogInformation("Scan sonucu işlendi: ScanRunId={ScanRunId} Status={Status} FindingCount={FindingCount}", message.ScanRunId, message.Status, message.Findings.Count);
    }

    /// <summary>
    /// Asıl işleme mantığı — RabbitMQ/DI'dan bağımsız, doğrudan test
    /// edilebilir statik metot (`SuppressionExpiryJob.RunOnceAsync` ile
    /// aynı desen).
    /// </summary>
    public static async Task HandleMessageAsync(
        QodrionDbContext db, IAuditLogger audit, ILogger logger, ScanCompleted message, CancellationToken cancellationToken)
    {
        var scanRun = await db.ScanRuns.FindAsync([message.ScanRunId], cancellationToken);
        if (scanRun is null)
        {
            logger.LogWarning("ScanCompleted: ScanRun bulunamadı (ScanRunId={ScanRunId}).", message.ScanRunId);
            return;
        }

        // QODR-0105 — kullanıcı bu scan'i iptal etmiş; Worker'dan geç
        // gelen bu sonuç görmezden gelinir (durum değiştirilmez, bulgu/
        // risk skoru persist edilmez).
        if (scanRun.Status == ScanStatus.Cancelled)
        {
            logger.LogInformation(
                "ScanCompleted: ScanRun daha önce iptal edilmiş, geç gelen sonuç yok sayıldı (ScanRunId={ScanRunId}).",
                message.ScanRunId);
            return;
        }

        // QODR-0160 — teslim "en az bir kez"dir (outbox/RabbitMQ yeniden teslimi): aynı scan için
        // ikinci bir sonuç, bulguları/risk skorunu ÇİFTLEMEMELİ.
        if (scanRun.Status is ScanStatus.Completed or ScanStatus.PartialCompleted or ScanStatus.Failed)
        {
            logger.LogInformation(
                "ScanCompleted: ScanRun zaten sonuçlanmış ({Status}), yinelenen sonuç yok sayıldı (ScanRunId={ScanRunId}).",
                scanRun.Status, message.ScanRunId);
            return;
        }

        if (!Enum.TryParse<ScanStatus>(message.Status, ignoreCase: true, out var status))
        {
            logger.LogWarning("ScanCompleted: bilinmeyen Status={Status} (ScanRunId={ScanRunId}).", message.Status, message.ScanRunId);
            status = ScanStatus.Failed;
        }

        scanRun.Status = status;
        scanRun.FinishedAtUtc = DateTime.UtcNow;

        var project = await db.Projects.FindAsync([message.ProjectId], cancellationToken);

        // QODR-0119 — v6.1 §13 "Raw analyzer output: 30 gün, debug ve
        // doğrulama için". Policy Lite filtresinden VE `Finding` olarak
        // persist edilmeden ÖNCEKİ, Worker'ın gönderdiği TAM listeyi
        // ayrı bir tabloya yazar — bir kural devre dışı bırakıldığında
        // bulgunun hiç tespit edilmediği mi yoksa tespit edilip
        // filtrelendiği mi ayırt edilebilsin diye (bkz. ArtifactRetentionJob).
        if (project is not null && message.Findings.Count > 0)
        {
            db.RawAnalyzerOutputs.Add(new RawAnalyzerOutput
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                TenantId = project.TenantId,
                RawFindingsJson = JsonSerializer.Serialize(message.Findings),
            });
        }

        // v6.1 bölüm 10 — Policy Lite: aktif pack'te disable edilmiş bir
        // kuralın bulguları DB'ye yazılmaz ve risk skoruna dahil edilmez.
        // Yalnızca bu andan sonra tamamlanan scan'leri etkiler; geçmiş
        // scan'lerdeki bulgular geriye dönük değiştirilmez (bilinçli MVP
        // kararı, bkz. QODR-0039).
        //
        // QODR-0155 — bu sorgu daha önce TENANT'A BAKMIYORDU: herhangi bir
        // tenant'ın PolicyPack'inde disable edilmiş bir RuleId, TÜM
        // tenant'ların bu scan'deki bulgularını filtreliyordu. `project`
        // null ise (teorik olarak olmamalı — FK zorunlu) hangi tenant'a ait
        // olduğu bilinmediğinden, güvenli taraf: hiçbir kural filtrelenmez.
        var disabledRuleIdSet = project is null
            ? []
            : (await db.PolicyRules
                .Where(r => r.PolicyPack!.TenantId == project.TenantId && r.PolicyPack!.IsActive && !r.IsEnabled)
                .Select(r => r.RuleId)
                .ToListAsync(cancellationToken))
                .ToHashSet();

        var newFindings = new List<Finding>();
        var filteredByPolicyCount = 0;
        var policyHiddenSeriousCount = 0; // QODR-0173 Policy gate: kapatılmış kuralların gizlediği High/Critical bulgular
        foreach (var f in message.Findings)
        {
            if (disabledRuleIdSet.Contains(f.RuleId))
            {
                filteredByPolicyCount++;
                if (f.Severity.Equals("High", StringComparison.OrdinalIgnoreCase) || f.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase))
                {
                    policyHiddenSeriousCount++;
                }

                continue;
            }

            var finding = new Finding
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                RuleId = f.RuleId,
                Title = f.Title,
                Category = Enum.Parse<FindingCategory>(f.Category, ignoreCase: true),
                Severity = Enum.Parse<FindingSeverity>(f.Severity, ignoreCase: true),
                Confidence = Enum.Parse<FindingConfidence>(f.Confidence, ignoreCase: true),
                FilePath = f.FilePath,
                LineStart = f.LineStart,
                LineEnd = f.LineEnd,
                EvidenceType = f.EvidenceType,
                EvidenceHash = f.EvidenceHash,
                AnalyzerName = f.AnalyzerName,
                AnalyzerVersion = f.AnalyzerVersion,
                RemediationHint = f.RemediationHint,
            };
            newFindings.Add(finding);
            db.Findings.Add(finding);
            db.FindingEvidences.Add(NewEvidence(finding, f.RedactedSnippet));
        }

        // QODR-0117 — incremental scan: `message.SkippedFiles`teki (bu
        // scan'de değişmediği için file-local analyzer'ların yeniden
        // işlemediği) dosyaların önceki scan'deki bulguları, LifecycleStatus/
        // AssignedToUserId AYNEN korunarak bu yeni ScanRun'a taşınır. Böylece
        // "sonuçta bu ScanRun'ın bulgu listesi" hâlâ tam ve doğru kalır.
        if (message.SkippedFiles is { Count: > 0 } skippedFiles)
        {
            var previousScan = await db.ScanRuns
                .Where(s => s.ProjectId == message.ProjectId && s.Id != scanRun.Id)
                .OrderByDescending(s => s.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

            if (previousScan is not null)
            {
                var skippedFileSet = skippedFiles.ToHashSet();
                var carryForwardCandidates = await db.Findings
                    .Where(f => f.ScanRunId == previousScan.Id
                        && skippedFileSet.Contains(f.FilePath)
                        && IncrementalCapableAnalyzerNames.Contains(f.AnalyzerName)
                        && !AlwaysFreshRuleIds.Contains(f.RuleId)
                        && f.LifecycleStatus != FindingLifecycleStatus.Fixed)
                    .ToListAsync(cancellationToken);

                // QODR-0171 — taşınan bulgunun kanıt bağlamı (varsa) da taşınır.
                var oldIds = carryForwardCandidates.Select(c => c.Id).ToList();
                var oldSnippets = (await db.FindingEvidences
                        .Where(e => oldIds.Contains(e.FindingId) && e.RedactedSnippet != null)
                        .Select(e => new { e.FindingId, e.RedactedSnippet })
                        .ToListAsync(cancellationToken))
                    .GroupBy(e => e.FindingId)
                    .ToDictionary(g => g.Key, g => g.First().RedactedSnippet);

                foreach (var old in carryForwardCandidates)
                {
                    if (disabledRuleIdSet.Contains(old.RuleId))
                    {
                        filteredByPolicyCount++;
                        if (old.Severity is FindingSeverity.High or FindingSeverity.Critical)
                        {
                            policyHiddenSeriousCount++;
                        }

                        continue;
                    }

                    var carried = new Finding
                    {
                        Id = Guid.NewGuid(),
                        ScanRunId = scanRun.Id,
                        RuleId = old.RuleId,
                        Title = old.Title,
                        Category = old.Category,
                        Severity = old.Severity,
                        Confidence = old.Confidence,
                        FilePath = old.FilePath,
                        LineStart = old.LineStart,
                        LineEnd = old.LineEnd,
                        EvidenceType = old.EvidenceType,
                        EvidenceHash = old.EvidenceHash,
                        AnalyzerName = old.AnalyzerName,
                        AnalyzerVersion = old.AnalyzerVersion,
                        RemediationHint = old.RemediationHint,
                        LifecycleStatus = old.LifecycleStatus,
                        AssignedToUserId = old.AssignedToUserId,
                    };
                    newFindings.Add(carried);
                    db.Findings.Add(carried);
                    db.FindingEvidences.Add(NewEvidence(carried, oldSnippets.GetValueOrDefault(old.Id)));
                }
            }
        }

        // QODR-0117 — bir SONRAKİ scan'in incremental isteyebilmesi için
        // referans noktası; incremental istenmemiş olsa bile doldurulur.
        if (message.FileHashesJson is not null)
        {
            scanRun.FileHashesJson = message.FileHashesJson;
        }

        // QODR-0171 — v6.1 RepositorySnapshot: scan'in baktığı kaynağın kimliği (commit/dal + dosya dizini özeti).
        if (project is not null && (message.CommitSha is not null || message.Branch is not null || message.FileHashesJson is not null))
        {
            var (fileCount, indexSha) = SummarizeFileHashIndex(message.FileHashesJson);
            var snapshot = new RepositorySnapshot
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                CommitSha = message.CommitSha,
                Branch = message.Branch,
                FileCount = fileCount,
                FileHashIndexSha256 = indexSha,
            };
            db.RepositorySnapshots.Add(snapshot);
            scanRun.SnapshotId = snapshot.Id;
        }

        if (message.Signals?.BuildTest is { } buildTestSignal)
        {
            scanRun.BuildTestResultJson = JsonSerializer.Serialize(buildTestSignal);
        }

        scanRun.ScoreSummaryJson = JsonSerializer.Serialize(new
        {
            findingCount = newFindings.Count,
            bySeverity = newFindings
                .GroupBy(f => f.Severity.ToString())
                .ToDictionary(g => g.Key, g => g.Count()),
            filteredByPolicyCount,
            reason = message.Reason,
        });

        if (project is not null && message.TechStackJson is not null)
        {
            project.TechStackJson = message.TechStackJson;
        }

        var reopenedCount = 0;
        var reopenedSeriousCount = 0; // QODR-0173 PostRemediation gate
        if (project is not null && newFindings.Count > 0)
        {
            // v6.1 bölüm 8.5: Fixed olarak işaretlenmiş bir bulgu, aynı
            // rule_id+file_path ile bu projenin sonraki bir scan'inde
            // tekrar tespit edilirse Reopened'a döner.
            var ruleFilePairs = newFindings.Select(f => (f.RuleId, f.FilePath)).Distinct().ToList();
            var previouslyFixed = await db.Findings
                .Include(f => f.ScanRun)
                .Where(f => f.LifecycleStatus == FindingLifecycleStatus.Fixed && f.ScanRun!.ProjectId == project.Id)
                .ToListAsync(cancellationToken);

            foreach (var oldFinding in previouslyFixed)
            {
                if (!ruleFilePairs.Contains((oldFinding.RuleId, oldFinding.FilePath)))
                {
                    continue;
                }

                oldFinding.LifecycleStatus = FindingLifecycleStatus.Reopened;
                reopenedCount++;
                if (oldFinding.Severity is FindingSeverity.High or FindingSeverity.Critical)
                {
                    reopenedSeriousCount++;
                }

                await audit.LogAsync(project.TenantId, "FindingStatusChanged", nameof(Finding), oldFinding.Id.ToString(),
                    actorId: null, metadata: new { From = "Fixed", To = "Reopened", Reason = "ReappearedInScan", ScanRunId = scanRun.Id });
            }
        }

        if (project is not null && status is ScanStatus.Completed or ScanStatus.PartialCompleted)
        {
            // QODR-0173 — gerçek sinyaller: bağımlılık grafı (Blast Radius) ve ölçülen kapsam (Test Coverage Risk).
            var riskSignals = new RiskSignals(message.Signals?.ProjectImpacts, message.Signals?.BuildTest?.LineCoveragePercent);
            var riskResult = RiskScoreCalculator.Calculate(newFindings, project.Criticality, riskSignals);

            // QODR-0082: tenant başına yapılandırılabilir gate eşikleri;
            // hiç özelleştirilmemiş bir tenant için (kayıt yok) davranış
            // önceki sabit-kod eşikleriyle birebir aynı kalır.
            var gateConfig = await db.GateThresholdConfigs
                .FirstOrDefaultAsync(g => g.TenantId == project.TenantId, cancellationToken);
            var gateMatrix = GateMatrix.Evaluate(new GateInputs(
                riskResult.OverallScore,
                newFindings,
                BuildTestRequested: scanRun.BuildTestEnabled,
                BuildTest: message.Signals?.BuildTest,
                PolicyHiddenSeriousFindings: policyHiddenSeriousCount,
                ReopenedFindings: reopenedCount,
                ReopenedSeriousFindings: reopenedSeriousCount,
                WarnThreshold: gateConfig?.WarnThreshold ?? GateEvaluator.DefaultWarnThreshold,
                BlockThreshold: gateConfig?.BlockThreshold ?? GateEvaluator.DefaultBlockThreshold));
            var gateResult = gateMatrix.Overall;
            var legacyIndex = LegacyObsolescenceIndexCalculator.Calculate(newFindings);
            var factors = riskResult.Factors with { LegacyObsolescenceIndex = legacyIndex };

            db.RiskScores.Add(new RiskScore
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                OverallScore = riskResult.OverallScore,
                FactorsJson = JsonSerializer.Serialize(factors),
                GateResult = gateResult,
                GatesJson = JsonSerializer.Serialize(gateMatrix.Gates),
                CategoryScoresJson = riskResult.CategoryScores is null ? null : JsonSerializer.Serialize(riskResult.CategoryScores),
                ScopeType = RiskScore.ScopeTypes.Scan,
                ScopeId = scanRun.Id,
                ThresholdsJson = gateConfig is null
                    ? GateEvaluator.ThresholdsJson(GateEvaluator.DefaultWarnThreshold, GateEvaluator.DefaultBlockThreshold, tenantConfigured: false)
                    : GateEvaluator.ThresholdsJson(gateConfig.WarnThreshold, gateConfig.BlockThreshold, tenantConfigured: true),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static FindingEvidence NewEvidence(Finding finding, string? redactedSnippet) => new()
    {
        Id = Guid.NewGuid(),
        FindingId = finding.Id,
        EvidenceType = finding.EvidenceType,
        Location = FindingEvidence.FormatLocation(finding.FilePath, finding.LineStart, finding.LineEnd),
        SnippetHash = finding.EvidenceHash,
        RedactedSnippet = FindingEvidence.Truncate(redactedSnippet),
    };

    /// <summary>Dosya→hash dizininin boyutu ve sıralı (yol, hash) çiftlerinin SHA256'sı; dizin okunamazsa (null, null).</summary>
    internal static (int? Count, string? Sha256) SummarizeFileHashIndex(string? fileHashesJson)
    {
        if (fileHashesJson is null)
        {
            return (null, null);
        }

        Dictionary<string, string>? index;
        try
        {
            index = JsonSerializer.Deserialize<Dictionary<string, string>>(fileHashesJson);
        }
        catch (JsonException)
        {
            return (null, null); // bozuk dizin: özet çıkarılamaz, scan sonucu yine de işlenir
        }

        if (index is null)
        {
            return (null, null);
        }

        var canonical = string.Join("\n", index.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "\0" + kv.Value));
        return (index.Count, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonical))));
    }
}
