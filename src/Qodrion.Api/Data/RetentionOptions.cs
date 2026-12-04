namespace Qodrion.Api.Data;

/// <summary>
/// QODR-0166 — saklama (retention) süreleri YAPILANDIRILABİLİR (v6.1 bölüm 13). Eskiden her job'da sabit
/// <c>static readonly</c> idi. Varsayılanlar v6.1 değerleridir; bölüm "Retention" ile (veya ortam değişkeni
/// <c>Retention__ReportDays</c> vb.) değiştirilir. Süreler gün cinsindendir ve pozitif olmalıdır.
/// </summary>
public class RetentionOptions
{
    public const string SectionName = "Retention";

    public int ReportDays { get; set; } = 180;
    public int PatchRunDays { get; set; } = 180;
    public int PromptRunDays { get; set; } = 90;
    public int RawAnalyzerOutputDays { get; set; } = 30;
    public int ScanArtifactDays { get; set; } = 7;

    /// <summary>QODR-0172 — Suppression kaydı, BİTİŞ tarihinden bu kadar gün sonra silinir (v6.1: "Expiry + 365 gün").</summary>
    public int SuppressionDaysAfterExpiry { get; set; } = 365;
}
