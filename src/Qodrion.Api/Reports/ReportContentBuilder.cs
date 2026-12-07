using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using static Qodrion.Api.Ai.AiCompletionPostProcessor;

namespace Qodrion.Api.Reports;

/// <summary>
/// Bir `ScanRun`a ait `Project`/`Finding`/`RiskScore` verisini
/// renderer'lardan (Markdown/DOCX/PDF) bağımsız, format-nötr bir
/// <see cref="ReportContentModel"/>'e dönüştürür.
/// </summary>
public static class ReportContentBuilder
{
    private const int TopCriticalFindingsLimit = 10;

    public static async Task<ReportContentModel> BuildAsync(
        QodrionDbContext db, Guid scanRunId, IAiProviderResolver aiProviderResolver, ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var scanRun = await db.ScanRuns
            .Include(s => s.Project)
            .Include(s => s.Findings)
                .ThenInclude(f => f.Evidence)
            .Include(s => s.RiskScore)
            .FirstOrDefaultAsync(s => s.Id == scanRunId, cancellationToken)
            ?? throw new InvalidOperationException($"ScanRun bulunamadı: {scanRunId}");

        var findings = scanRun.Findings.ToList();
        var riskScore = scanRun.RiskScore;
        var factors = riskScore?.FactorsJson is not null
            ? JsonSerializer.Deserialize<RiskFactorBreakdown>(riskScore.FactorsJson)
            : null;

        var executiveSummary = new ExecutiveSummarySection(
            scanRun.Project?.Name ?? "Unknown",
            scanRun.Id,
            scanRun.FinishedAtUtc,
            riskScore?.OverallScore ?? 0,
            riskScore?.GateResult.ToString() ?? "Pending",
            findings.Count,
            findings.Count(f => f.Severity == FindingSeverity.Critical));

        var technicalHealth = new TechnicalHealthSection(
            riskScore?.OverallScore ?? 0,
            factors?.SeverityFactor ?? 0,
            factors?.BusinessCriticalityFactor ?? 0,
            factors?.BlastRadiusFactor ?? 0,
            factors?.TestCoverageRiskFactor ?? 0,
            factors?.ConfidenceFactor ?? 0,
            factors?.LegacyObsolescenceIndex ?? 0,
            LegacyObsolescenceIndexCalculator.Categorize(factors?.LegacyObsolescenceIndex ?? 0));

        var criticalFindings = new CriticalFindingsSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Critical or FindingSeverity.High)
                .OrderByDescending(f => f.Severity)
                .ThenByDescending(f => f.Confidence)
                .Take(TopCriticalFindingsLimit)
                .Select(ToSummary)
                .ToList());

        var quickWins = new QuickWinsSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Low or FindingSeverity.Medium
                    && f.Confidence == FindingConfidence.High)
                .Select(ToSummary)
                .ToList());

        var riskHeatmap = new RiskHeatmapSection(
            findings
                .GroupBy(f => (f.Category, f.Severity))
                .Select(g => new RiskHeatmapCell(g.Key.Category.ToString(), g.Key.Severity.ToString(), g.Count()))
                .OrderBy(c => c.Category)
                .ThenBy(c => c.Severity)
                .ToList());

        var technicalDebt = new TechnicalDebtSection(
            findings.Where(f => f.Category == FindingCategory.Legacy).Select(ToSummary).ToList());

        var remediationPlan = new RemediationPlanSection(
            findings
                .Where(f => f.Severity is FindingSeverity.Critical or FindingSeverity.High
                    && !string.IsNullOrWhiteSpace(f.RemediationHint))
                .Select(f => new RemediationItem(f.RuleId, f.Title, f.Severity.ToString(), f.RemediationHint!))
                .ToList());

        var evidenceAppendix = new EvidenceAppendixSection(
            findings
                // QODR-0171 — kanıt yeni FindingEvidence modelinden okunur; (eski/geri doldurulmamış) kayıt yoksa Finding alanlarına düşülür.
                .Select(f => (Finding: f, Evidence: f.Evidence.OrderBy(e => e.CreatedAtUtc).FirstOrDefault()))
                .Select(x => new EvidenceRow(
                    x.Finding.RuleId, x.Finding.FilePath, x.Finding.LineStart, x.Finding.LineEnd,
                    x.Evidence?.EvidenceType ?? x.Finding.EvidenceType,
                    x.Evidence is null ? x.Finding.EvidenceHash : x.Evidence.SnippetHash,
                    x.Finding.AnalyzerName))
                .ToList());

        // QODR-0094 — arka planda çalışan bu kod yolunun bir ClaimsPrincipal'ı
        // yok; tenant, HTTP endpoint'lerinin aksine zaten yüklenmiş olan
        // scanRun.Project'ten çözülür. Project teorik olarak null olabilir
        // (orphaned scan run) — bu durumda AI hiç çağrılmaz.
        var tenantId = scanRun.Project?.TenantId;
        var aiProvider = tenantId is { } resolvedTenantId
            ? await aiProviderResolver.ResolveAsync(resolvedTenantId, cancellationToken)
            : null;
        var modernizationRoadmap = await BuildModernizationRoadmapAsync(
            db, tenantId, findings, aiProvider, logger, cancellationToken);
        var narrative = await BuildNarrativeAsync(db, tenantId, findings, aiProvider, logger, cancellationToken);

        return new ReportContentModel(
            executiveSummary, technicalHealth, criticalFindings, quickWins,
            riskHeatmap, technicalDebt, remediationPlan, evidenceAppendix, modernizationRoadmap, narrative);
    }

    /// <summary>
    /// QODR-0079 — Sprint 6/11'de iki kez ertelenen "AI narrative → gerçek
    /// rapora enjeksiyon" boşluğunu kapatır. `ReportGenerationWorker` zaten
    /// arka planda, HTTP isteğinden bağımsız çalıştığından, burada gerçek
    /// bir AI çağrısı yapılması güvenlidir. Legacy bulgusu yoksa hiçbir
    /// çağrı yapılmaz; sağlayıcı hata verirse rapor bütünüyle başarısız
    /// olmaz, yalnızca bu bölüm "üretilemedi" durumunda kalır.
    /// </summary>
    private static async Task<ModernizationRoadmapSection> BuildModernizationRoadmapAsync(
        QodrionDbContext db, Guid? tenantId, IReadOnlyList<Finding> findings, IAiProvider? aiProvider, ILogger logger,
        CancellationToken cancellationToken)
    {
        var legacyFindings = findings.Where(f => f.Category == FindingCategory.Legacy).ToList();
        if (legacyFindings.Count == 0 || tenantId is null)
        {
            return new ModernizationRoadmapSection(false, null, "SkippedNoLegacyFindings");
        }

        var contextResults = new List<AiContextResult>();
        foreach (var finding in legacyFindings)
        {
            contextResults.Add(await AiContextBuilder.BuildAsync(db, finding.Id, cancellationToken));
        }

        var contexts = contextResults.Select(r => r.Context).ToList();
        var redactionApplied = contextResults.Any(r => r.RedactionApplied);

        var legacyObsolescenceIndex = LegacyObsolescenceIndexCalculator.Calculate(findings);
        var legacyObsolescenceCategory = LegacyObsolescenceIndexCalculator.Categorize(legacyObsolescenceIndex);

        var template = PromptTemplateRegistry.BuildModernizationRoadmapPrompt(
            contexts, legacyObsolescenceIndex, legacyObsolescenceCategory);
        var completion = await TryCompleteAsync(aiProvider!, template.PromptText, logger, cancellationToken);
        if (completion is null)
        {
            return new ModernizationRoadmapSection(true, null, "GenerationFailed");
        }

        var (responseText, status, finalRedactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
            completion.Text, contexts, redactionApplied);

        await PersistPromptRunAsync(
            db, tenantId.Value, legacyFindings.Select(f => f.Id).ToList(), template, completion, responseText,
            finalRedactionApplied, status, cancellationToken, reviewReason);

        return new ModernizationRoadmapSection(true, responseText, "Generated");
    }

    /// <summary>
    /// QODR-0092 — `BuildModernizationRoadmapAsync` ile aynı desen, ama
    /// yalnızca Legacy değil **tüm bulgular** context olarak kullanılır
    /// (bağımsız `POST /api/ai/generate-report-narrative` endpoint'iyle
    /// aynı kapsam). Sağlayıcı hatası rapor üretimini bütünüyle
    /// başarısız kılmaz.
    /// </summary>
    private static async Task<NarrativeSection> BuildNarrativeAsync(
        QodrionDbContext db, Guid? tenantId, IReadOnlyList<Finding> findings, IAiProvider? aiProvider, ILogger logger,
        CancellationToken cancellationToken)
    {
        if (findings.Count == 0 || tenantId is null)
        {
            return new NarrativeSection(null, "SkippedNoFindings");
        }

        var contextResults = new List<AiContextResult>();
        foreach (var finding in findings)
        {
            contextResults.Add(await AiContextBuilder.BuildAsync(db, finding.Id, cancellationToken));
        }

        var contexts = contextResults.Select(r => r.Context).ToList();
        var redactionApplied = contextResults.Any(r => r.RedactionApplied);

        var template = PromptTemplateRegistry.BuildGenerateReportNarrativePrompt(contexts);
        var completion = await TryCompleteAsync(aiProvider!, template.PromptText, logger, cancellationToken);
        if (completion is null)
        {
            return new NarrativeSection(null, "GenerationFailed");
        }

        var (responseText, status, finalRedactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
            completion.Text, contexts, redactionApplied);

        await PersistPromptRunAsync(
            db, tenantId.Value, findings.Select(f => f.Id).ToList(), template, completion, responseText,
            finalRedactionApplied, status, cancellationToken, reviewReason);

        return new NarrativeSection(responseText, "Generated");
    }

    private static FindingSummary ToSummary(Finding f) => new(
        f.RuleId, f.Title, f.Category.ToString(), f.Severity.ToString(), f.Confidence.ToString(),
        f.FilePath, f.LineStart, f.RemediationHint);
}
