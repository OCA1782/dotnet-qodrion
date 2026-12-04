using System.Text.RegularExpressions;

namespace Qodrion.Messaging;

public record SecretRedactionResult(string Text, int MatchCount)
{
    public bool RedactionApplied => MatchCount > 0;
}

/// <summary>
/// QODR-0170 — v6.1 §1.1.1 Redaction Middleware çekirdeği. Hem Api (AI'a giden metin) hem Worker (FindingEvidence.redacted_snippet)
/// AYNI kuralları kullansın diye ortak kaynaktır (kaynak olarak bağlanır). Savunma derinliği: yanlış pozitif tolere edilir
/// (olası sır sızdırmaktan iyidir); TC kimlik no ve IBAN yine de sağlama toplamıyla doğrulanır (sıradan sayılar maskelenmesin).
/// Kapsam: AWS anahtarı, özel anahtar bloğu, JWT, Bearer jetonu, URL içi kimlik bilgisi, bağlantı dizesi kimlik/parola,
/// genel sır atamaları, TC kimlik no, IBAN, e-posta.
/// </summary>
public static partial class SecretRedactor
{
    public const string Placeholder = "[REDACTED]";

    public static SecretRedactionResult Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new SecretRedactionResult(text ?? string.Empty, 0);
        }

        var count = 0;
        var result = text;
        result = Replace(result, PrivateKeyBlockPattern(), _ => Placeholder, ref count);
        result = Replace(result, AwsAccessKeyPattern(), _ => Placeholder, ref count);
        result = Replace(result, JwtPattern(), _ => Placeholder, ref count);
        result = Replace(result, BearerPattern(), m => $"{m.Groups[1].Value}{Placeholder}", ref count);
        result = Replace(result, UrlCredentialPattern(), m => $"{m.Groups[1].Value}{Placeholder}@", ref count);
        result = Replace(result, ConnectionStringIdentityPattern(), m => $"{m.Groups[1].Value}={Placeholder}", ref count);
        result = Replace(result, GenericSecretAssignmentPattern(), m => $"{m.Groups[1].Value}={Placeholder}", ref count);
        result = Replace(result, IbanPattern(), m => IsValidIban(m.Value) ? Placeholder : m.Value, ref count);
        result = Replace(result, TcKimlikPattern(), m => IsValidTcKimlik(m.Value) ? Placeholder : m.Value, ref count);
        result = Replace(result, EmailPattern(), _ => Placeholder, ref count);
        return new SecretRedactionResult(result, count);
    }

    private static string Replace(string input, Regex pattern, MatchEvaluator evaluator, ref int count)
    {
        var local = 0;
        var output = pattern.Replace(input, m =>
        {
            var replacement = evaluator(m);
            if (replacement != m.Value)
            {
                local++;
            }

            return replacement;
        });
        count += local;
        return output;
    }

    /// <summary>T.C. kimlik numarası: 11 hane, ilk hane 0 değil; 10. hane = ((tekler·7) − çiftler) mod 10; 11. hane = ilk 10'un toplamı mod 10.</summary>
    public static bool IsValidTcKimlik(string value)
    {
        if (value.Length != 11 || value[0] == '0' || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        var d = value.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = (((odd * 7) - even) % 10 + 10) % 10;
        return d[9] == tenth && d[10] == d.Take(10).Sum() % 10;
    }

    /// <summary>IBAN: 15-34 karakter, ISO 13616 mod-97 = 1 (boşluklar yok sayılır).</summary>
    public static bool IsValidIban(string value)
    {
        var compact = value.Replace(" ", string.Empty).ToUpperInvariant();
        if (compact.Length is < 15 or > 34 || !compact.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        var rearranged = compact[4..] + compact[..4];
        var remainder = 0;
        foreach (var c in rearranged)
        {
            var piece = char.IsAsciiDigit(c) ? (c - '0').ToString() : (c - 'A' + 10).ToString();
            foreach (var digit in piece)
            {
                remainder = (remainder * 10 + (digit - '0')) % 97;
            }
        }

        return remainder == 1;
    }

    [GeneratedRegex("AKIA[0-9A-Z]{16}")]
    private static partial Regex AwsAccessKeyPattern();

    [GeneratedRegex(@"-----BEGIN ([A-Z]+ )?PRIVATE KEY-----[\s\S]*?-----END ([A-Z]+ )?PRIVATE KEY-----")]
    private static partial Regex PrivateKeyBlockPattern();

    /// <summary>JWT: üç base64url parça, başlık ve yük "eyJ" (= '{"') ile başlar.</summary>
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*")]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"(?i)(\bbearer\s+)[A-Za-z0-9._~+/=-]{8,}")]
    private static partial Regex BearerPattern();

    /// <summary><c>scheme://user:pass@host</c> — yalnızca kimlik bilgisi maskelenir.</summary>
    [GeneratedRegex(@"(?i)\b([a-z][a-z0-9+.-]*://)[^\s/:@]+:[^\s/@]+@")]
    private static partial Regex UrlCredentialPattern();

    /// <summary>Bağlantı dizesindeki kullanıcı kimliği (PII): <c>User Id=…</c>, <c>Uid=…</c>.</summary>
    [GeneratedRegex(@"(?i)\b(user\s*id|uid)\s*=\s*[^;""'\r\n]+")]
    private static partial Regex ConnectionStringIdentityPattern();

    /// <summary>
    /// Hem JSON stili (<c>"Password": "value"</c>) hem bağlantı dizesi stili (<c>Password=value;</c>) atamaları yakalar; gerçek bir sır olup
    /// olmadığını değerlendirmez — amaç yanlış pozitifi önlemek değil, olası hiçbir sırrın dışarı sızmamasıdır.
    /// </summary>
    [GeneratedRegex(
        """(?i)(api[_-]?key|apikey|secret|client[_-]?secret|token|password|pwd|connectionstring|accountkey|sharedaccesskey)["']?\s*[:=]\s*["']?(?<value>[^;"'\s]{6,})""")]
    private static partial Regex GenericSecretAssignmentPattern();

    /// <summary>11 haneli sayı adayı (öncesi/sonrası rakam değil); sağlama toplamı <see cref="IsValidTcKimlik"/> ile doğrulanır.</summary>
    [GeneratedRegex(@"(?<!\d)[1-9]\d{10}(?!\d)")]
    private static partial Regex TcKimlikPattern();

    /// <summary>IBAN adayı: 2 harf + 2 rakam + 11-30 alfanümerik (boşluklu gruplar dahil); mod-97 ile doğrulanır.</summary>
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){2,7}(?:\s?[A-Z0-9]{1,4})?\b")]
    private static partial Regex IbanPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();
}
