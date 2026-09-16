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

    public static PromptTemplateResult BuildExplainFindingPrompt(AiContext context)
    {
        var prompt = $"""
            You are a security/code-quality assistant. Explain the following finding in
            clear, technical language for a developer. Base your explanation ONLY on the
            evidence below — do not invent additional issues or claims beyond it.

            RuleId: {context.RuleId}
            Category: {context.Category}
            Severity: {context.Severity}
            Confidence: {context.Confidence}
            File: {context.FilePath}
            Title: {context.RedactedTitle}
            """;

        return new PromptTemplateResult(ExplainFindingTemplateId, Version1, prompt);
    }

    public static PromptTemplateResult BuildSuggestRemediationPrompt(AiContext context)
    {
        var prompt = $"""
            You are a security/code-quality assistant. Suggest a low-risk remediation plan
            for the following finding, including an impact note and a rollback note. Do NOT
            propose changes to authentication, payment, order, invoice, or transaction
            boundary logic, and do NOT propose merging to the main branch or auto-merging —
            any change must be reviewed and applied manually by the user.

            RuleId: {context.RuleId}
            Category: {context.Category}
            Severity: {context.Severity}
            File: {context.FilePath}
            Title: {context.RedactedTitle}
            RemediationHint: {context.RedactedRemediationHint ?? "(none provided)"}
            """;

        return new PromptTemplateResult(SuggestRemediationTemplateId, Version1, prompt);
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
