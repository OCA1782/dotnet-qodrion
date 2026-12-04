namespace Qodrion.Api.Ai;

public record RedactionResult(string Text, bool RedactionApplied, int MatchCount);

/// <summary>
/// v6.1 bölüm 1.1.1 "Redaction Middleware" — "Secret, token, connection
/// string, PII ... maskelemesi yapar. AI çağrısından önce zorunlu
/// güvenlik katmanıdır." Bilinen pattern'lere dayalı, savunma derinliği
/// (defense-in-depth) amaçlı bir tarayıcıdır — `Finding` alanları zaten
/// Worker analyzer'ları tarafından büyük ölçüde redakte edilmiş
/// durumdadır (bkz. `GitleaksSecretScanner`, QODR-0013); bu katman AI'a
/// giden serbest metni bir kez daha tarar.
/// </summary>
public static class RedactionMiddleware
{
    /// <summary>
    /// QODR-0170 — kurallar Api ve Worker'ın ortak kaynağı <see cref="Qodrion.Messaging.SecretRedactor"/>'dadır (AWS anahtarı, özel anahtar,
    /// JWT, Bearer, URL içi kimlik bilgisi, bağlantı dizesi, genel sır atamaları, TC kimlik no, IBAN, e-posta).
    /// </summary>
    public static RedactionResult Redact(string? text)
    {
        var result = Qodrion.Messaging.SecretRedactor.Redact(text);
        return new RedactionResult(result.Text, result.RedactionApplied, result.MatchCount);
    }
}
