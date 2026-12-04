using System.Text;
using System.Text.RegularExpressions;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0170 — YAPISAL hallucination guard (v6.1 §1.1.1 "evidence dışına taşmayı kontrol eder"). Eski guard yalnızca yanıtta RuleId/Category/
/// Severity kelimesi arıyordu; bu sınıf yanıtın ATIFLARINI bağlamdaki gerçeklerle karşılaştırır:
/// <list type="number">
/// <item><b>RuleId:</b> yanıttaki her <c>QD-…-NNN</c> kimliği bağlamlardan birinde olmalı (uydurma kural → reddedilir).</item>
/// <item><b>Dosya:</b> dizin içeren bir yol (<c>src/Foo/Bar.cs</c>) bağlamdaki bir <c>FilePath</c>'in sonu/başıyla eşleşmeli; dizinsiz ad
/// (<c>appsettings.json</c>, <c>Program.cs</c>) tavsiye metninde doğal olduğundan yalnızca bir SATIR atfıyla birlikte (<c>Bar.cs:42</c>) denetlenir.</item>
/// <item><b>Satır:</b> "line 42", "satır 42", "L42", "Bar.cs:42" atıfları bulgunun satırları ya da gösterilen kod diliminin satırları olmalı;
/// satır bilgisi hiç yoksa her satır atfı uydurmadır.</item>
/// </list>
/// Güvenlik amacı: model "src/Payments/Gateway.cs satır 880'de ..." gibi var olmayan bir konumu gerçekmiş gibi sunarsa kullanıcı yanlış koda yönlendirilir.
/// </summary>
public static partial class AiGroundingValidator
{
    public static bool IsGrounded(string responseText, IReadOnlyList<AiContext> contexts) => Violations(responseText, contexts).Count == 0;

    public static IReadOnlyList<string> Violations(string responseText, IReadOnlyList<AiContext> contexts)
    {
        var violations = new List<string>();

        var knownRules = contexts.Select(c => c.RuleId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in RuleIdPattern().Matches(responseText))
        {
            if (!knownRules.Contains(m.Value))
            {
                violations.Add($"Bağlamda olmayan kural: {m.Value}");
            }
        }

        var knownPaths = contexts.Select(c => Normalize(c.FilePath)).Where(p => p.Length > 0).ToList();
        var allowedLines = AllowedLines(contexts);

        foreach (Match m in FileReferencePattern().Matches(responseText))
        {
            var path = Normalize(m.Groups["path"].Value);
            var hasDirectory = path.Contains('/');
            var line = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value) : (int?)null;

            var knownFile = knownPaths.Any(k => PathsMatch(k, path));
            if (hasDirectory && !knownFile)
            {
                violations.Add($"Bağlamda olmayan dosya: {m.Groups["path"].Value}");
                continue;
            }

            if (line is not null)
            {
                if (!knownFile)
                {
                    violations.Add($"Bağlamda olmayan dosyaya satır atfı: {m.Groups["path"].Value}:{line}");
                }
                else if (!allowedLines.Contains(line.Value))
                {
                    violations.Add($"Geçersiz satır atfı: {m.Groups["path"].Value}:{line}");
                }
            }
        }

        foreach (Match m in LineReferencePattern().Matches(responseText))
        {
            foreach (var number in new[] { m.Groups["a"], m.Groups["b"] }.Where(g => g.Success).Select(g => int.Parse(g.Value)))
            {
                if (!allowedLines.Contains(number))
                {
                    violations.Add($"Geçersiz satır atfı: {number}");
                }
            }
        }

        return violations;
    }

    /// <summary>Bulgunun satırları + gösterilen dilimin satır numaraları (<c>"12: kod"</c> biçimi).</summary>
    private static HashSet<int> AllowedLines(IReadOnlyList<AiContext> contexts)
    {
        var allowed = new HashSet<int>();
        foreach (var c in contexts)
        {
            if (c.LineStart is { } start)
            {
                for (var i = start; i <= Math.Max(start, c.LineEnd ?? start) && i - start < 500; i++)
                {
                    allowed.Add(i);
                }
            }

            if (c.RedactedSnippet is not null)
            {
                foreach (Match m in SnippetLinePattern().Matches(c.RedactedSnippet))
                {
                    allowed.Add(int.Parse(m.Groups[1].Value));
                }
            }
        }

        return allowed;
    }

    private static string Normalize(string path) => path.Replace('\\', '/').Trim().TrimStart('.', '/');

    /// <summary>Tam ya da kısmi (yanıttaki yol, bağlamdaki yolun son bölümü ya da tersi) eşleşme; ad karşılaştırması büyük/küçük harf duyarsız.</summary>
    private static bool PathsMatch(string known, string mentioned) =>
        known.EndsWith(mentioned, StringComparison.OrdinalIgnoreCase) ||
        mentioned.EndsWith(known, StringComparison.OrdinalIgnoreCase) ||
        (!mentioned.Contains('/') && string.Equals(Path.GetFileName(known), mentioned, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\bQD-[A-Z]+-[A-Z]+-\d{3}\b")]
    private static partial Regex RuleIdPattern();

    /// <summary>"dizin/Dosya.uzantı" veya "Dosya.uzantı", ardından isteğe bağlı ":42" / " (line 42)" / ", satır 42".</summary>
    [GeneratedRegex(
        @"(?<path>(?:[\w.\-]+[/\\])*[\w.\-]+\.(?:csproj|cshtml|cs|slnx|sln|json|config|xml|yaml|yml|props|targets|razor|tsx|ts|js|sql)(?![\w]))(?:(?::(?<line>\d{1,6})\b)|(?:\s*[(,]?\s*(?:line|satır|satir)\s+(?<line>\d{1,6})\b))?",
        RegexOptions.IgnoreCase)]
    private static partial Regex FileReferencePattern();

    /// <summary>"line 42", "satır 42", "satırlar 10-12", "L42"; aralıkta iki uç da denetlenir.</summary>
    [GeneratedRegex(@"\b(?:lines?|satır(?:lar)?|satir(?:lar)?)\s+(?<a>\d{1,6})(?:\s*[-–]\s*(?<b>\d{1,6}))?|\bL(?<a>\d{1,6})\b", RegexOptions.IgnoreCase)]
    private static partial Regex LineReferencePattern();

    [GeneratedRegex(@"^(\d+): ", RegexOptions.Multiline)]
    private static partial Regex SnippetLinePattern();
}

/// <summary>
/// QODR-0170 — Türkçe + İngilizce yasaklı öneri eşleştirmesi için metin katlama: küçük harf + Türkçe harfleri ASCII'ye indirger
/// (ı/İ/ş/ğ/ü/ö/ç) ve tipografik kesme işaretlerini düzler; böylece "Main'e BİRLEŞTİR" ile "main'e birlestir" aynı eşleşir.
/// </summary>
public static class TurkishTextFolding
{
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(ch switch
            {
                'ı' or 'İ' or 'I' => 'i',
                'ş' or 'Ş' => 's',
                'ğ' or 'Ğ' => 'g',
                'ü' or 'Ü' => 'u',
                'ö' or 'Ö' => 'o',
                'ç' or 'Ç' => 'c',
                '’' or '‘' or '`' or '´' => '\'',
                _ => char.ToLowerInvariant(ch),
            });
        }

        return sb.ToString();
    }
}
