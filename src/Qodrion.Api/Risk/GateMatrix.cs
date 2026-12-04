using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;

namespace Qodrion.Api.Risk;

/// <summary>QODR-0173 — beş gate'in adları (v5.2.6.2 gate kümesi; v6.1 yalnızca tek gate tanımlar, diğer dördü bu görevde eklendi).</summary>
public static class GateNames
{
    public const string BuildTest = "BuildTest";
    public const string Security = "Security";
    public const string Policy = "Policy";
    public const string ReleaseRisk = "ReleaseRisk";
    public const string PostRemediation = "PostRemediation";
}

/// <summary>`Result`: Pass | Warn | Block | NotEvaluated (gate'in girdisi yok/istenmedi).</summary>
public record GateDecision(string Gate, string Result, string Reason);

/// <summary>Gate matrisinin girdileri. Tamamı saf veri — DB/saat bağımlılığı yok (kesin değer testi için).</summary>
public record GateInputs(
    int OverallScore,
    IReadOnlyList<Finding> Findings,
    bool BuildTestRequested,
    BuildTestMessage? BuildTest,
    int PolicyHiddenSeriousFindings,
    int ReopenedFindings,
    int ReopenedSeriousFindings,
    int WarnThreshold = GateEvaluator.DefaultWarnThreshold,
    int BlockThreshold = GateEvaluator.DefaultBlockThreshold);

public record GateMatrixResult(IReadOnlyList<GateDecision> Gates, GateResult Overall);

/// <summary>
/// QODR-0173 — beş ayrı gate; <see cref="GateResult"/> (tarama geneli karar) değerlendirilen gate'lerin EN KÖTÜSÜDÜR:
/// <list type="bullet">
/// <item><b>BuildTest</b>: istenmediyse NotEvaluated; Passed→Pass; BuildFailed/TestsFailed→<b>Block</b>; TimedOut veya
/// istendi-ama-çalışamadı (NotRun)→Warn (doğrulama yapılamadı, "geçti" denemez ama bloklamak da haksızlık olur).</item>
/// <item><b>Security</b>: Critical + Security kategorisinde bulgu→Block (eşiklerden bağımsız sabit kural), aksi Pass.</item>
/// <item><b>ReleaseRisk</b>: toplam skor eşikleri (tenant yapılandırması): ≥block→Block, ≥warn→Warn.</item>
/// <item><b>Policy</b> (YALNIZCA BİLGİ — genel kararı etkilemez): aktif policy pack'te kapatılmış bir kural High/Critical bulguları
/// gizlediyse Warn ("riskli rule disable", v6.1 §10). Kural kapatma zaten Admin + gerekçe + audit ister; bilinçli bir karar her taramada
/// sürekli Warn üretmemeli (mevcut davranış: gizlenen bulgular skora/gate'e girmez). Görünürlük içindir.</item>
/// <item><b>PostRemediation</b>: düzeltildi sayılan (Fixed) bulgu bu taramada yeniden çıktıysa (Reopened): High/Critical ise Block, değilse Warn.</item>
/// </list>
/// </summary>
public static class GateMatrix
{
    public static GateMatrixResult Evaluate(GateInputs input)
    {
        var gates = new List<GateDecision>
        {
            EvaluateBuildTest(input),
            EvaluateSecurity(input),
            EvaluatePolicy(input),
            EvaluateReleaseRisk(input),
            EvaluatePostRemediation(input),
        };

        return new GateMatrixResult(gates, Worst(gates));
    }

    /// <summary>Genel kararı etkilemeyen, yalnızca görünürlük sağlayan gate'ler.</summary>
    public static readonly IReadOnlySet<string> AdvisoryGates = new HashSet<string> { GateNames.Policy };

    private static GateResult Worst(IEnumerable<GateDecision> gates) =>
        gates.Where(g => !AdvisoryGates.Contains(g.Gate)).Select(g => g.Result switch { "Block" => GateResult.Block, "Warn" => GateResult.Warn, _ => GateResult.Pass }).DefaultIfEmpty(GateResult.Pass).Max();

    internal static GateDecision EvaluateBuildTest(GateInputs input)
    {
        if (!input.BuildTestRequested)
        {
            return new GateDecision(GateNames.BuildTest, "NotEvaluated", "Build/Test doğrulaması istenmedi.");
        }

        var result = input.BuildTest;
        return result?.Outcome switch
        {
            "Passed" => new GateDecision(GateNames.BuildTest, "Pass", "Build ve testler başarılı."),
            "BuildFailed" => new GateDecision(GateNames.BuildTest, "Block", $"Build başarısız ({result.BuildErrors} hata)."),
            "TestsFailed" => new GateDecision(GateNames.BuildTest, "Block", $"{result.TestsFailed ?? 0} test başarısız."),
            "TimedOut" => new GateDecision(GateNames.BuildTest, "Warn", result.Reason ?? "Build/Test zaman aşımına uğradı."),
            _ => new GateDecision(GateNames.BuildTest, "Warn", result?.Reason ?? "Build/Test istendi ama çalıştırılamadı."),
        };
    }

    internal static GateDecision EvaluateSecurity(GateInputs input)
    {
        var criticalSecurity = input.Findings.Count(f => f.Severity == FindingSeverity.Critical && f.Category == FindingCategory.Security);
        return criticalSecurity > 0
            ? new GateDecision(GateNames.Security, "Block", $"{criticalSecurity} Critical güvenlik bulgusu (eşikten bağımsız otomatik Block).")
            : new GateDecision(GateNames.Security, "Pass", "Critical güvenlik bulgusu yok.");
    }

    internal static GateDecision EvaluateReleaseRisk(GateInputs input) =>
        input.OverallScore >= input.BlockThreshold
            ? new GateDecision(GateNames.ReleaseRisk, "Block", $"Risk skoru {input.OverallScore} ≥ Block eşiği {input.BlockThreshold}.")
            : input.OverallScore >= input.WarnThreshold
                ? new GateDecision(GateNames.ReleaseRisk, "Warn", $"Risk skoru {input.OverallScore} ≥ Warn eşiği {input.WarnThreshold}.")
                : new GateDecision(GateNames.ReleaseRisk, "Pass", $"Risk skoru {input.OverallScore} < Warn eşiği {input.WarnThreshold}.");

    internal static GateDecision EvaluatePolicy(GateInputs input) =>
        input.PolicyHiddenSeriousFindings > 0
            ? new GateDecision(GateNames.Policy, "Warn", $"Policy pack'te kapatılmış kurallar {input.PolicyHiddenSeriousFindings} High/Critical bulguyu gizledi (bilgi: genel kararı etkilemez).")
            : new GateDecision(GateNames.Policy, "Pass", "Policy, High/Critical bulgu gizlemedi.");

    internal static GateDecision EvaluatePostRemediation(GateInputs input) =>
        input.ReopenedSeriousFindings > 0
            ? new GateDecision(GateNames.PostRemediation, "Block", $"Düzeltilmiş {input.ReopenedSeriousFindings} High/Critical bulgu yeniden ortaya çıktı.")
            : input.ReopenedFindings > 0
                ? new GateDecision(GateNames.PostRemediation, "Warn", $"Düzeltilmiş {input.ReopenedFindings} bulgu yeniden ortaya çıktı.")
                : new GateDecision(GateNames.PostRemediation, "Pass", "Düzeltilmiş bulgu yeniden çıkmadı.");
}
