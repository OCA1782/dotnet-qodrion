using System.Text.RegularExpressions;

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
public static partial class RedactionMiddleware
{
    private const string Placeholder = "[REDACTED]";

    public static RedactionResult Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new RedactionResult(text ?? string.Empty, false, 0);
        }

        var matchCount = 0;
        var result = text;

        result = ReplaceWithCount(result, AwsAccessKeyPattern(), _ => Placeholder, ref matchCount);
        result = ReplaceWithCount(result, PrivateKeyBlockPattern(), _ => Placeholder, ref matchCount);
        result = ReplaceWithCount(result, GenericSecretAssignmentPattern(), m => $"{m.Groups[1].Value}={Placeholder}", ref matchCount);
        result = ReplaceWithCount(result, EmailPattern(), _ => Placeholder, ref matchCount);

        return new RedactionResult(result, matchCount > 0, matchCount);
    }

    private static string ReplaceWithCount(string input, Regex pattern, MatchEvaluator evaluator, ref int matchCount)
    {
        var count = 0;
        var output = pattern.Replace(input, m =>
        {
            count++;
            return evaluator(m);
        });
        matchCount += count;
        return output;
    }

    [GeneratedRegex("AKIA[0-9A-Z]{16}")]
    private static partial Regex AwsAccessKeyPattern();

    [GeneratedRegex(@"-----BEGIN ([A-Z]+ )?PRIVATE KEY-----[\s\S]*?-----END ([A-Z]+ )?PRIVATE KEY-----")]
    private static partial Regex PrivateKeyBlockPattern();

    /// <summary>
    /// Hem JSON stili (<c>"Password": "value"</c>) hem connection-string
    /// stili (<c>Password=value;</c>) atamaları yakalar; gerçek bir secret
    /// olup olmadığını değerlendirmez (Worker analyzer'larının aksine) —
    /// bu katmanın amacı yanlış pozitifi önlemek değil, hiçbir olası
    /// secret'ın AI'a sızmamasını garanti etmektir.
    /// </summary>
    [GeneratedRegex(
        """(?i)(api[_-]?key|apikey|secret|token|password|pwd|connectionstring)["']?\s*[:=]\s*["']?(?<value>[^;"'\s]{6,})""")]
    private static partial Regex GenericSecretAssignmentPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();
}
