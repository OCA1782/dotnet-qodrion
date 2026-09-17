namespace Qodrion.Api.Reports;

/// <summary>
/// v6.1 bölüm 16 — format-bağımsız (Markdown/DOCX/PDF renderer'larının
/// hepsinin tükettiği) rapor içerik modeli. Dokümanın orijinal 8
/// bölümüne, QODR-0079'da bir 9.'su (`ModernizationRoadmap`), QODR-0092'de
/// bir 10.'su (`Narrative`) eklendi.
/// </summary>
public record ReportContentModel(
    ExecutiveSummarySection ExecutiveSummary,
    TechnicalHealthSection TechnicalHealth,
    CriticalFindingsSection CriticalFindings,
    QuickWinsSection QuickWins,
    RiskHeatmapSection RiskHeatmap,
    TechnicalDebtSection TechnicalDebt,
    RemediationPlanSection RemediationPlan,
    EvidenceAppendixSection EvidenceAppendix,
    ModernizationRoadmapSection ModernizationRoadmap,
    NarrativeSection Narrative);

/// <summary>CTO/Yönetici için üst düzey özet.</summary>
public record ExecutiveSummarySection(
    string ProjectName,
    Guid ScanRunId,
    DateTime? ScanCompletedAtUtc,
    int OverallRiskScore,
    string GateResult,
    int TotalFindingCount,
    int CriticalFindingCount);

/// <summary>Risk skoru + faktör kırılımı + Legacy Obsolescence Index.</summary>
public record TechnicalHealthSection(
    int OverallScore,
    int SeverityFactor,
    int BusinessCriticalityFactor,
    int BlastRadiusFactor,
    int TestCoverageRiskFactor,
    int ConfidenceFactor,
    int LegacyObsolescenceIndex,
    string LegacyObsolescenceCategory);

public record FindingSummary(
    string RuleId,
    string Title,
    string Category,
    string Severity,
    string Confidence,
    string FilePath,
    int? LineStart,
    string? RemediationHint);

/// <summary>Critical/High severity bulguları, en çok N (bkz. ReportContentBuilder).</summary>
public record CriticalFindingsSection(IReadOnlyList<FindingSummary> Findings);

/// <summary>Düşük efor/yüksek etki: Low/Medium severity + yüksek confidence.</summary>
public record QuickWinsSection(IReadOnlyList<FindingSummary> Findings);

public record RiskHeatmapCell(string Category, string Severity, int Count);

/// <summary>Kategori × severity kırılım tablosu (sayısal).</summary>
public record RiskHeatmapSection(IReadOnlyList<RiskHeatmapCell> Cells);

/// <summary>Legacy kategorisindeki tüm bulgular.</summary>
public record TechnicalDebtSection(IReadOnlyList<FindingSummary> Findings);

public record RemediationItem(string RuleId, string Title, string Severity, string RemediationHint);

/// <summary>Her Critical/High bulgu için RemediationHint listesi (boş olanlar hariç).</summary>
public record RemediationPlanSection(IReadOnlyList<RemediationItem> Items);

public record EvidenceRow(
    string RuleId,
    string FilePath,
    int? LineStart,
    int? LineEnd,
    string EvidenceType,
    string? EvidenceHash,
    string AnalyzerName);

/// <summary>Tüm bulguların tam listesi (kanıt detayları dahil).</summary>
public record EvidenceAppendixSection(IReadOnlyList<EvidenceRow> Rows);

/// <summary>
/// QODR-0079 — v6.1 bölüm 1.1 "Legacy modernization roadmap"'in gerçek
/// rapora enjeksiyonu. `Status`: `"Generated"` (AI çağrısı başarılı,
/// `RoadmapText` dolu, redakte edilmiş), `"SkippedNoLegacyFindings"`
/// (scan run'da Legacy bulgusu yok, hiç AI çağrısı yapılmadı) veya
/// `"GenerationFailed"` (AI sağlayıcısı hata verdi — rapor yine de
/// başarıyla tamamlanır, yalnızca bu bölüm eksik kalır).
/// </summary>
public record ModernizationRoadmapSection(bool HasLegacyFindings, string? RoadmapText, string Status);

/// <summary>
/// QODR-0092 — `generate-report-narrative` endpoint'inin (Sprint 6)
/// gerçek rapora enjeksiyonu. `ModernizationRoadmapSection`'ın aksine
/// (yalnızca Legacy bulguları) **tüm bulgular** context olarak
/// kullanılır. `Status`: `"Generated"` (AI çağrısı başarılı, redakte
/// edilmiş), `"SkippedNoFindings"` (scan run'da hiç bulgu yok, hiç AI
/// çağrısı yapılmadı) veya `"GenerationFailed"` (AI sağlayıcısı hata
/// verdi — rapor yine de başarıyla tamamlanır, yalnızca bu bölüm eksik
/// kalır).
/// </summary>
public record NarrativeSection(string? NarrativeText, string Status);
