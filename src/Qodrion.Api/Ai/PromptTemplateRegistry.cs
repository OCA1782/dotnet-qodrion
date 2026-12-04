namespace Qodrion.Api.Ai;

public record PromptTemplateResult(string TemplateId, string TemplateVersion, string PromptText);

/// <summary>
/// v6.1 bölüm 1.1.1 "Prompt Template Registry" — senaryo bazlı,
/// versiyonlu sabit şablonlar. Her AI çıktısı `TemplateId`+
/// `TemplateVersion` ile izlenir (`PromptRun`, QODR-0042). Şablon
/// metinlerinin kendisi dokümanda verilmiyor; bu görevde ilk kez
/// tasarlandı.
/// </summary>
public static class PromptTemplateRegistry
{
    public const string ExplainFindingTemplateId = "ExplainFinding";
    public const string SuggestRemediationTemplateId = "SuggestRemediation";
    public const string GenerateReportNarrativeTemplateId = "GenerateReportNarrative";
    public const string ModernizationRoadmapTemplateId = "ModernizationRoadmap";
    private const string Version1 = "1";

    /// <summary>
    /// QODR-0150 — kullanıcı geri bildirimi: statik "Kural Bilgisi" paneli
    /// (bkz. `web/lib/rule-knowledge-base.ts`) eklendikten sonra, Açıkla/
    /// Remediation Öner'in de AYNI genel kural açıklamasını/kod örneğini
    /// tekrar üretmesi anlamsız hale geldi. v3, bu iki AI özelliğini kasıtlı
    /// olarak farklılaştırır: Kural Bilgisi "bu TÜR bulgu genel olarak ne
    /// demek" sorusunu statik olarak yanıtlarken, Açıkla/Remediation Öner
    /// artık yalnızca BU bulgunun güncel, bulguya özgü durumuna (lifecycle
    /// status, scan'in risk skoru/gate sonucuna katkısı, Qodrion'un kendi
    /// onay/dry-run akışındaki sıradaki adım) odaklanır — jenerik açıklama/
    /// kod örneğini kasıtlı olarak TEKRARLAMAZ.
    /// </summary>
    private const string Version3 = "3";

    /// <summary>QODR-0170: prompt'a AST dilimi (redakte, satır numaralı kod parçası) eklendi; "kaynak kodu görmedin" kısıtı dilimle sınırlandı.</summary>
    private const string Version4 = "4";

    /// <summary>Dilim yoksa boş; varsa satır numaralı kod bloğu + AI'ya yalnızca bunu görebildiği talimatı.</summary>
    private static string SnippetBlock(AiContext context) =>
        string.IsNullOrWhiteSpace(context.RedactedSnippet)
            ? "Code excerpt: (none — the source code was not provided)"
            : $"""
              Code excerpt (redacted, line-numbered; this is the ONLY code you can see — cite lines only from these numbers):
              ```
              {context.RedactedSnippet}
              ```
              """;

    public static PromptTemplateResult BuildExplainFindingPrompt(AiContext context)
    {
        var prompt = $"""
            RuleId: {context.RuleId}
            Category: {context.Category}
            Severity: {context.Severity}
            Confidence: {context.Confidence}
            File: {context.FilePath}
            Title: {context.RedactedTitle}
            Lifecycle Status: {context.LifecycleStatus}
            {SnippetBlock(context)}
            Scan Overall Risk Score: {context.OverallRiskScore?.ToString() ?? "(henüz hesaplanmadı)"}
            Scan Gate Result: {context.GateResult ?? "(henüz hesaplanmadı)"}

            You are a security/code-quality assistant integrated into Qodrion. The user is
            already shown a separate, static, rule-level reference panel ("Kural Bilgisi")
            that explains in general what this RuleId/Category means and shows a generic
            before/after code example for it — do NOT repeat that generic explanation or
            produce another generic code example. Instead, explain THIS SPECIFIC finding's
            current situation, grounded ONLY in the evidence above. You have NOT been given
            the project's full source code, only this metadata and (if shown) the short excerpt —
            never claim to quote or describe code outside it, and never cite a file, line or
            RuleId that is not listed above.

            Respond in Markdown with exactly these two sections, in this order:
            ## Bu Bulgunun Güncel Durumu
            Explain what the current Lifecycle Status means for this finding right now, and
            whether/how it is contributing to the scan's current Gate Result and Overall
            Risk Score above (if provided).
            ## Şimdi Ne Yapmalı
            A short, direct recommendation for the single next action appropriate to this
            specific Lifecycle Status (e.g. incelemeye almak, bir remediation planı
            başlatmak, riski kabul etmek) — not a generic code fix.
            """;

        return new PromptTemplateResult(ExplainFindingTemplateId, Version4, prompt);
    }

    public static PromptTemplateResult BuildSuggestRemediationPrompt(AiContext context)
    {
        var prompt = $"""
            RuleId: {context.RuleId}
            Category: {context.Category}
            Severity: {context.Severity}
            File: {context.FilePath}
            Title: {context.RedactedTitle}
            RemediationHint: {context.RedactedRemediationHint ?? "(none provided)"}
            Lifecycle Status: {context.LifecycleStatus}
            {SnippetBlock(context)}

            You are a security/code-quality assistant integrated into Qodrion. The user is
            already shown a separate, static, rule-level reference panel ("Kural Bilgisi")
            with a generic before/after code example for this RuleId — do NOT repeat a
            generic code example. Instead, produce a concrete ACTION PLAN for resolving
            THIS specific finding using Qodrion's own remediation workflow, grounded ONLY in
            the evidence above (including the RemediationHint, if provided). Do NOT propose
            changes to authentication, payment, order, invoice, or transaction boundary
            logic, and do NOT propose merging to the main branch or auto-merging — any
            change must be reviewed and applied manually by the user. You have NOT been
            given the project's full source code, only this metadata and (if shown) the short
            excerpt; never cite a file, line or RuleId that is not listed above.

            Respond in Markdown with exactly these three sections, in this order:
            ## Bu Bulguya Özel Öneri
            Build on the RemediationHint above (if provided) for a recommendation specific
            to this file and finding, without inventing code you cannot see.
            ## Qodrion İçinde Sıradaki Adım
            A concrete next step using Qodrion's own workflow — selecting this finding and
            creating a Remediation Plan, how many approvals to require given the Severity,
            and triggering a Dry-Run once approved. Tailor this to the Lifecycle Status
            above (e.g. if it's already InReview or has a plan, say so).
            ## Etki ve Geri Alma
            An impact note and a rollback note for this change.
            """;

        return new PromptTemplateResult(SuggestRemediationTemplateId, Version4, prompt);
    }

    public static PromptTemplateResult BuildGenerateReportNarrativePrompt(IReadOnlyList<AiContext> contexts)
    {
        var findingLines = contexts.Select(c =>
            $"- [{c.Severity}] {c.RuleId} ({c.Category}) in {c.FilePath}: {c.RedactedTitle}");

        var prompt = $"""
            You are a security/code-quality assistant. Write a concise, executive-summary
            style narrative for the following scan findings. Base your narrative ONLY on
            the findings listed below — do not invent additional issues.

            Findings:
            {string.Join('\n', findingLines)}
            """;

        return new PromptTemplateResult(GenerateReportNarrativeTemplateId, Version1, prompt);
    }

    /// <summary>
    /// QODR-0078 — v6.1 bölüm 1.1 "Legacy modernization roadmap". Yalnızca
    /// Legacy kategorisi bulgularına dayanır (bkz. `AiEndpoints`'in bu
    /// prompt için bulguları nasıl filtrelediği); Legacy Obsolescence
    /// Index (bölüm 8.3), AI'a önceliklendirme için bağlam olarak verilir.
    /// </summary>
    public static PromptTemplateResult BuildModernizationRoadmapPrompt(
        IReadOnlyList<AiContext> legacyContexts, int legacyObsolescenceIndex, string legacyObsolescenceCategory)
    {
        var findingLines = legacyContexts.Select(c =>
            $"- [{c.Severity}] {c.RuleId} in {c.FilePath}: {c.RedactedTitle}");

        var prompt = $"""
            You are a security/code-quality assistant. Produce a prioritized modernization
            roadmap for the following legacy findings. Base the roadmap ONLY on the
            findings listed below — do not invent additional issues, and do not propose
            merging to main or auto-merging; every change must be reviewed manually.

            Legacy Obsolescence Index: {legacyObsolescenceIndex} ({legacyObsolescenceCategory}). Findings:
            {string.Join('\n', findingLines)}
            """;

        return new PromptTemplateResult(ModernizationRoadmapTemplateId, Version1, prompt);
    }
}
