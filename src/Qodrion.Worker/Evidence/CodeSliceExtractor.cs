using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Messaging;

namespace Qodrion.Worker.Evidence;

/// <summary>
/// QODR-0170 — v6.1 §1.1.1 "AST Context Slicer": AI'a tüm dosya değil, bulgunun bulunduğu ÜYENİN (metot/ctor/özellik…) kısa, redakte
/// edilmiş dilimi gider. C# için Roslyn sözdizimi ağacıyla kapsayan üye bulunur (kısaysa tamamı; uzunsa imza + bulgu çevresi);
/// diğer dosyalar için bulgu çevresindeki pencere. Çıktı satır numaralı (<c>"12: kod"</c>) ve <see cref="MaxChars"/> ile sınırlıdır —
/// AI yanıtındaki satır atıfları bu numaralarla doğrulanır (hallucination guard).
/// GÜVENLİK: (1) sır bulguları (<see cref="NoSnippetRules"/>) için hiçbir kod DIŞARI ÇIKMAZ; (2) her dilim <see cref="SecretRedactor"/>'dan geçer;
/// (3) okunamayan/çok büyük/ikili dosyada dilim üretilmez (null).
/// </summary>
public static class CodeSliceExtractor
{
    public const int MaxChars = 480; // API 500'e kırpar; "…" işaretine pay bırakılır
    private const int MaxFileBytes = 1_000_000;
    private const int MaxMemberLines = 20;
    private const int WindowRadius = 3;

    /// <summary>Değerin kendisi sır olan kurallar: bağlam bile sızdırmasın diye dilim hiç üretilmez.</summary>
    public static readonly IReadOnlySet<string> NoSnippetRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "QD-DOTNET-SEC-001" };

    public static string? Extract(string filePath, string ruleId, int? lineStart, int? lineEnd)
    {
        if (lineStart is null or < 1 || NoSnippetRules.Contains(ruleId))
        {
            return null;
        }

        string text;
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length > MaxFileBytes)
            {
                return null;
            }

            text = File.ReadAllText(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (text.Contains('\0'))
        {
            return null; // ikili
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var start = lineStart.Value;
        var end = Math.Max(start, lineEnd ?? start);
        if (start > lines.Length)
        {
            return null;
        }

        end = Math.Min(end, lines.Length);

        var (from, to) = filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            ? SliceCSharp(text, start, end, lines.Length)
            : Window(start, end, lines.Length);

        return Render(lines, from, to, start, end);
    }

    /// <summary>Kapsayan üye kısaysa tamamı; uzunsa imza satırı + bulgu çevresi (pencere). Üye yoksa pencere.</summary>
    private static (int From, int To) SliceCSharp(string text, int start, int end, int lineCount)
    {
        SyntaxTree tree;
        try
        {
            tree = CSharpSyntaxTree.ParseText(text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Window(start, end, lineCount);
        }

        var root = tree.GetRoot();
        var sourceText = tree.GetText();
        if (start > sourceText.Lines.Count)
        {
            return Window(start, end, lineCount);
        }

        var span = sourceText.Lines[start - 1].Span;
        var member = root.FindNode(span, getInnermostNodeForTie: true)
            .AncestorsAndSelf()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m => m is not BaseNamespaceDeclarationSyntax and not TypeDeclarationSyntax and not EnumDeclarationSyntax);

        if (member is null)
        {
            return Window(start, end, lineCount);
        }

        var memberStart = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var memberEnd = member.GetLocation().GetLineSpan().EndLinePosition.Line + 1;
        if (memberEnd - memberStart + 1 <= MaxMemberLines)
        {
            return (memberStart, Math.Min(memberEnd, lineCount));
        }

        // Uzun üye: imza (ilk satır) + bulgu çevresi; Render ikisi arasına "…" koyar.
        var (windowFrom, windowTo) = Window(start, end, lineCount);
        return (Math.Min(memberStart, windowFrom), windowTo);
    }

    private static (int From, int To) Window(int start, int end, int lineCount) =>
        (Math.Max(1, start - WindowRadius), Math.Min(lineCount, end + WindowRadius));

    private static string? Render(string[] lines, int from, int to, int findingStart, int findingEnd)
    {
        var builder = new StringBuilder();
        var truncated = false;

        // Çok uzun aralık: önce imza + bulgu çevresi, ara kısım "…".
        var include = new List<int>();
        if (to - from + 1 > MaxMemberLines)
        {
            include.Add(from);
            var windowFrom = Math.Max(from + 1, findingStart - WindowRadius);
            var windowTo = Math.Min(to, findingEnd + WindowRadius);
            if (windowFrom > from + 1)
            {
                include.Add(-1); // "…" işareti
            }

            for (var i = windowFrom; i <= windowTo; i++)
            {
                include.Add(i);
            }
        }
        else
        {
            for (var i = from; i <= to; i++)
            {
                include.Add(i);
            }
        }

        foreach (var number in include)
        {
            var piece = number < 0 ? "…" : $"{number}: {lines[number - 1].TrimEnd()}";
            var redacted = number < 0 ? piece : SecretRedactor.Redact(piece).Text;
            if (builder.Length + redacted.Length + 1 > MaxChars)
            {
                truncated = true;
                break;
            }

            builder.Append(redacted).Append('\n');
        }

        var result = builder.ToString().TrimEnd('\n');
        if (result.Length == 0)
        {
            return null; // ilk satır bile sığmadı
        }

        return truncated ? result + "\n…" : result;
    }
}
