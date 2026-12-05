using System.Text;

namespace Qodrion.Worker.Remediation;

/// <summary>
/// QODR-0175 — `git apply` ile uygulanabilir GERÇEK birleşik (unified) diff: aynı dosyaya yığılmış birden çok yama için tek, doğru satır
/// ofsetli hunk'lar (eski şablonların bağlamsız, bağımsız diff'leri yığılmış yamalarda ofsetleri bozardı). Satır sonları (CRLF) satırların
/// parçası olarak korunur; bağlam 3 satır; "\ No newline at end of file" işaretleri doğru yazılır.
/// </summary>
public static class UnifiedDiff
{
    private const int Context = 3;
    private const long MaxDpCells = 4_000_000;

    public static string Create(string path, string? oldText, string newText)
    {
        var oldLines = oldText is null ? [] : Split(oldText, out _);
        var newLines = Split(newText, out var newEndsWithNewline);
        var oldEndsWithNewline = true;
        if (oldText is not null)
        {
            Split(oldText, out oldEndsWithNewline);
        }

        var ops = Diff(oldLines, newLines);
        var sb = new StringBuilder();
        sb.Append(oldText is null ? "--- /dev/null\n" : $"--- a/{path}\n");
        sb.Append($"+++ b/{path}\n");

        var changeIndexes = ops.Select((op, i) => (op, i)).Where(x => x.op.Kind != ' ').Select(x => x.i).ToList();
        if (changeIndexes.Count == 0)
        {
            return sb.ToString();
        }

        // Yakın değişiklikleri (araları ≤ 2·bağlam) tek hunk'ta birleştir.
        var groups = new List<(int From, int To)>();
        var start = changeIndexes[0];
        var end = changeIndexes[0];
        foreach (var index in changeIndexes.Skip(1))
        {
            if (index - end <= 2 * Context + 1)
            {
                end = index;
            }
            else
            {
                groups.Add((start, end));
                start = end = index;
            }
        }

        groups.Add((start, end));

        foreach (var (from, to) in groups)
        {
            var hunkStart = Math.Max(0, from - Context);
            var hunkEnd = Math.Min(ops.Count - 1, to + Context);

            var oldStart = 1 + ops.Take(hunkStart).Count(o => o.Kind != '+');
            var newStart = 1 + ops.Take(hunkStart).Count(o => o.Kind != '-');
            var slice = ops.Skip(hunkStart).Take(hunkEnd - hunkStart + 1).ToList();
            var oldCount = slice.Count(o => o.Kind != '+');
            var newCount = slice.Count(o => o.Kind != '-');

            sb.Append($"@@ -{(oldCount == 0 ? oldStart - 1 : oldStart)},{oldCount} +{(newCount == 0 ? newStart - 1 : newStart)},{newCount} @@\n");
            foreach (var op in slice)
            {
                sb.Append(op.Kind).Append(op.Line).Append('\n');
                var lastOld = op.OldIndex == oldLines.Count - 1 && op.Kind != '+' && !oldEndsWithNewline;
                var lastNew = op.NewIndex == newLines.Count - 1 && op.Kind != '-' && !newEndsWithNewline;
                if (lastOld || lastNew)
                {
                    sb.Append("\\ No newline at end of file\n");
                }
            }
        }

        return sb.ToString();
    }

    private record Op(char Kind, string Line, int OldIndex, int NewIndex);

    /// <summary>Metni satırlara böler; satır sonu karakterleri (\r) satırda kalır. Son satır sonu yoksa <paramref name="endsWithNewline"/> false.</summary>
    private static List<string> Split(string text, out bool endsWithNewline)
    {
        endsWithNewline = text.Length == 0 || text[^1] == '\n';
        var lines = text.Split('\n').ToList();
        if (endsWithNewline && lines.Count > 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    private static List<Op> Diff(List<string> a, List<string> b)
    {
        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix] == b[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[a.Count - 1 - suffix] == b[b.Count - 1 - suffix])
        {
            suffix++;
        }

        var ops = new List<Op>();
        for (var i = 0; i < prefix; i++)
        {
            ops.Add(new Op(' ', a[i], i, i));
        }

        var aMid = a.Skip(prefix).Take(a.Count - prefix - suffix).ToList();
        var bMid = b.Skip(prefix).Take(b.Count - prefix - suffix).ToList();
        ops.AddRange(MiddleDiff(aMid, bMid, prefix));

        for (var i = suffix; i > 0; i--)
        {
            ops.Add(new Op(' ', a[^i], a.Count - i, b.Count - i));
        }

        return ops;
    }

    private static IEnumerable<Op> MiddleDiff(List<string> a, List<string> b, int offset)
    {
        if (a.Count == 0 || b.Count == 0 || (long)a.Count * b.Count > MaxDpCells)
        {
            // Boş taraf ya da çok büyük orta bölge: sil + ekle (geçerli ama kısa olmayabilir).
            for (var i = 0; i < a.Count; i++)
            {
                yield return new Op('-', a[i], offset + i, -1);
            }

            for (var j = 0; j < b.Count; j++)
            {
                yield return new Op('+', b[j], -1, offset + j);
            }

            yield break;
        }

        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        {
            for (var j = b.Count - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (a[x] == b[y])
            {
                yield return new Op(' ', a[x], offset + x, offset + y);
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                yield return new Op('-', a[x], offset + x, -1);
                x++;
            }
            else
            {
                yield return new Op('+', b[y], -1, offset + y);
                y++;
            }
        }

        for (; x < a.Count; x++)
        {
            yield return new Op('-', a[x], offset + x, -1);
        }

        for (; y < b.Count; y++)
        {
            yield return new Op('+', b[y], -1, offset + y);
        }
    }
}
