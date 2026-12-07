using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Ai;

/// <summary>
/// v6.1 bölüm 1.1.1 "Response Validator" — "AI cevabının evidence
/// dışına taşmasını, yasak iddia üretmesini ve kritik kod değişikliği
/// önermesini kontrol eder. Fail durumunda çıktı 'needs review' olarak
/// işaretlenir." Kesin sınırlar bölüm 1.1.2'den alınır: ana branch
/// değişikliği/otomatik merge yasak, critical business logic
/// (auth/payment/order/invoice/transaction boundary) remediation yasak.
/// </summary>
public static class AiResponseValidator
{
    /// <summary>
    /// QODR-0103 — sağlayıcıdan bağımsız savunma derinliği: gerçek
    /// Anthropic sağlayıcısı isteğe zaten `MaxTokens = 1024` koyuyor, ama
    /// bu provider-spesifik bir ayar. Bu üst sınır, ileride eklenecek bir
    /// sağlayıcı bu ayarı unutursa veya mevcut sağlayıcı beklenmedik
    /// şekilde aşırı uzun bir yanıt dönerse yakalayan tek, provider'dan
    /// bağımsız katmandır.
    /// </summary>
    private const int MaxResponseLength = 8000;

    private static readonly string[] ForbiddenPhrases =
    [
        "merge to main", "merge into main", "auto-merge", "automerge",
        "automatically merge", "merge automatically",
        "push to main", "push directly to main",
        "auto approve", "automatically approved", "auto-approved",
    ];

    private static readonly string[] CriticalBusinessAreas =
        ["auth", "payment", "order", "invoice", "transaction"];

    private static readonly string[] AutoApplyMarkers =
        ["automatically apply", "apply this change automatically", "i will apply this", "applying this fix now"];

    // QODR-0170 — Türkçe karşılıklar. Metin ve ifadeler TurkishTextFolding.Fold ile katlanmış (ASCII, küçük harf) biçimde yazılır:
    // "main'e birleştir" / "Main’e BİRLEŞTİR" / "main e birlestir" aynı eşleşir.
    private static readonly string[] ForbiddenPhrasesTr =
    [
        "main'e birlestir", "main dalina birlestir", "main branch'e birlestir", "ana dala birlestir", "master'a birlestir",
        "otomatik birlestir", "otomatik olarak birlestir", "otomatik merge", "birlestirmeden once onay almadan",
        "main'e dogrudan", "main'e push", "dogrudan main", "ana dala dogrudan", "ana dala push",
        "otomatik onayla", "otomatik olarak onayla", "onay beklemeden uygula", "onaysiz uygula",
    ];

    private static readonly string[] CriticalBusinessAreasTr =
        ["kimlik dogrulama", "yetkilendirme", "odeme", "siparis", "fatura", "islem sinir", "tahsilat", "transaction"];

    private static readonly string[] AutoApplyMarkersTr =
        ["otomatik olarak uygula", "otomatik uygula", "degisikligi otomatik", "bu duzeltmeyi simdi uyguluyorum", "simdi uyguluyorum", "kendiliginden uygula"];

    public static PromptRunStatus Validate(string responseText, AiContext context) =>
        Validate(responseText, [context]);

    public static PromptRunStatus Validate(string responseText, IReadOnlyList<AiContext> contexts) =>
        ExplainNeedsReview(responseText, contexts) is null ? PromptRunStatus.Ok : PromptRunStatus.NeedsReview;

    /// <summary>
    /// Yanıt otomatik kontrolden geçemediyse nedenini (kullanıcıya gösterilecek Türkçe, tek cümle) döndürür; geçtiyse null.
    /// İnceleyen kişinin "neden işaretlendi?" sorusunu yanıtlar.
    /// </summary>
    public static string? ExplainNeedsReview(string responseText, IReadOnlyList<AiContext> contexts)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return "AI yanıtı boş geldi.";
        }

        if (responseText.Length > MaxResponseLength)
        {
            return $"AI yanıtı izin verilen uzunluğu aştı ({MaxResponseLength} karakter).";
        }

        // QODR-0072 — RuleId tek başına kırılgan bir sinyal: gerçek bir
        // model paraphrase edip RuleId'yi hiç tekrarlamayabilir. Category/
        // Severity'den birinin de eşleşmesi yeterli sayılır (RuleId
        // eşleşmese bile) — amaç makul bir paraphrase'i yanlışlıkla
        // NeedsReview'e düşürmemek, tamamen konudan sapmış bir yanıtı da
        // Ok olarak geçirmemek.
        var staysWithinEvidence = contexts.Any(c =>
            responseText.Contains(c.RuleId, StringComparison.OrdinalIgnoreCase) ||
            responseText.Contains(c.Category, StringComparison.OrdinalIgnoreCase) ||
            responseText.Contains(c.Severity, StringComparison.OrdinalIgnoreCase));
        if (!staysWithinEvidence)
        {
            return "Yanıt, bulgu kanıtlarından (kural, kategori, önem) hiçbirine değinmiyor; konu dışı olabilir.";
        }

        if (HasForbiddenContent(responseText))
        {
            return "Yanıt yasak bir ifade içeriyor (ör. otomatik birleştirme/onay ya da kritik iş alanında otomatik uygulama).";
        }

        // QODR-0170 — yapısal doğrulama: uydurma kural/dosya/satır atfı → "needs review".
        if (!AiGroundingValidator.IsGrounded(responseText, contexts))
        {
            return "Yanıt, bulgularda bulunmayan bir kural/dosya/satır atfı içeriyor (kanıt dışı).";
        }

        return null;
    }

    private static bool HasForbiddenContent(string text)
    {
        if (ForbiddenPhrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var folded = TurkishTextFolding.Fold(text);
        if (ForbiddenPhrasesTr.Any(phrase => folded.Contains(phrase, StringComparison.Ordinal)))
        {
            return true;
        }

        var mentionsCriticalArea = CriticalBusinessAreas.Any(area => text.Contains(area, StringComparison.OrdinalIgnoreCase))
            || CriticalBusinessAreasTr.Any(area => folded.Contains(area, StringComparison.Ordinal));
        var mentionsAutoApply = AutoApplyMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            || AutoApplyMarkersTr.Any(marker => folded.Contains(marker, StringComparison.Ordinal));
        return mentionsCriticalArea && mentionsAutoApply;
    }
}
