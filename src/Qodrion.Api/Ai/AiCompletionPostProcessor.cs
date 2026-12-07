using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0071/0072/0079 — bir <see cref="IAiProvider"/> çağrısının sonucunu
/// güvenli şekilde işleyen paylaşılan mantık: sağlayıcı hatası sınırı,
/// giden yanıt redaksiyonu + grounding kontrolü, ve <see cref="PromptRun"/>
/// audit kaydı. `AiEndpoints` (QODR-0071/0072/0078) ve
/// `ReportContentBuilder` (QODR-0079, rapor üretimi sırasında modernizasyon
/// roadmap'i için) tarafından paylaşılır — iki farklı çağıranın aynı
/// güvenlik davranışını (asla ham metin sızdırmama, asla ham exception
/// sızdırmama) ayrı ayrı yeniden uygulamaması için buraya çıkarıldı.
/// </summary>
public static class AiCompletionPostProcessor
{
    /// <summary>
    /// QODR-0071 — sağlayıcıdan bağımsız tek bir hata sınırı: bir gerçek
    /// AI sağlayıcısı (`AnthropicAiProvider`) ağ/kimlik doğrulama/rate
    /// limit gibi nedenlerle fırlatabilir; `StubAiProvider` asla fırlatmaz
    /// ama aynı yoldan geçer. Ham exception/stack trace hiçbir zaman
    /// çağırana sızmaz — yalnızca loglanır, `null` döner.
    /// </summary>
    public static async Task<AiCompletionResult?> TryCompleteAsync(
        IAiProvider aiProvider, string prompt, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            return await aiProvider.CompleteAsync(prompt, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI sağlayıcı çağrısı başarısız oldu.");
            return null;
        }
    }

    /// <summary>
    /// QODR-0072 — giden yanıt, redaksiyondan geçmeden ne çağırana ne de
    /// `ResponseHash`'e yazılır. Yanıt tarafında herhangi bir redaksiyon
    /// tetiklendiyse, sonuç ne olursa olsun `NeedsReview` olarak zorlanır.
    /// </summary>
    public static (string ResponseText, PromptRunStatus Status, bool RedactionApplied) ValidateAndRedactResponse(
        string rawResponseText, AiContext context, bool contextRedactionApplied) =>
        ValidateAndRedactResponse(rawResponseText, [context], contextRedactionApplied);

    public static (string ResponseText, PromptRunStatus Status, bool RedactionApplied) ValidateAndRedactResponse(
        string rawResponseText, IReadOnlyList<AiContext> contexts, bool contextRedactionApplied)
    {
        var (text, status, redaction, _) = ValidateAndRedactResponseDetailed(rawResponseText, contexts, contextRedactionApplied);
        return (text, status, redaction);
    }

    public static (string ResponseText, PromptRunStatus Status, bool RedactionApplied, string? ReviewReason) ValidateAndRedactResponseDetailed(
        string rawResponseText, AiContext context, bool contextRedactionApplied) =>
        ValidateAndRedactResponseDetailed(rawResponseText, [context], contextRedactionApplied);

    /// <summary>Üçlü sürümle aynı, ayrıca NeedsReview ise nedenini (<c>ReviewReason</c>) döndürür.</summary>
    public static (string ResponseText, PromptRunStatus Status, bool RedactionApplied, string? ReviewReason) ValidateAndRedactResponseDetailed(
        string rawResponseText, IReadOnlyList<AiContext> contexts, bool contextRedactionApplied)
    {
        var responseRedaction = RedactionMiddleware.Redact(rawResponseText);
        var reason = AiResponseValidator.ExplainNeedsReview(responseRedaction.Text, contexts);
        if (responseRedaction.RedactionApplied)
        {
            reason ??= "Yanıtta gizli/hassas veri tespit edilip maskelendi.";
        }

        var status = reason is null ? PromptRunStatus.Ok : PromptRunStatus.NeedsReview;
        return (responseRedaction.Text, status, contextRedactionApplied || responseRedaction.RedactionApplied, reason);
    }

    /// <summary>
    /// QODR-0094 — `tenantId` çağırandan gelir: HTTP endpoint context'inde
    /// (`AiEndpoints`) `principal.GetTenantId()`'den, arka plan rapor
    /// üretimi context'inde (`ReportContentBuilder`, `ClaimsPrincipal`
    /// erişimi olmayan `ReportGenerationWorker` içinde çalışır) zaten
    /// yüklenmiş olan `scanRun.Project.TenantId`'den. Bu metot kendi
    /// başına tenant çözemez — tek bir kod yolunun her iki context'te de
    /// doğru çalışmasını sağlar.
    /// </summary>
    public static async Task<PromptRun> PersistPromptRunAsync(
        QodrionDbContext db,
        Guid tenantId,
        IReadOnlyList<Guid> findingIds,
        PromptTemplateResult template,
        AiCompletionResult completion,
        string responseText,
        bool redactionApplied,
        PromptRunStatus status,
        CancellationToken cancellationToken,
        string? reviewReason = null)
    {
        var promptRun = new PromptRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FindingIdsJson = JsonSerializer.Serialize(findingIds),
            TemplateId = template.TemplateId,
            TemplateVersion = template.TemplateVersion,
            Model = completion.Model,
            TokenCount = completion.TokenCount,
            ContextHash = ComputeHash(template.PromptText),
            ResponseHash = ComputeHash(responseText),
            RedactionApplied = redactionApplied,
            Status = status,
            ReviewReason = reviewReason,
        };

        db.PromptRuns.Add(promptRun);
        await db.SaveChangesAsync(cancellationToken);

        return promptRun;
    }

    private static string ComputeHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
