namespace Qodrion.Worker.Common;

/// <summary>
/// Analyzer'lar arasında paylaşılan, ignore-rule farkındalıklı dosya
/// gezinme yardımcısı (bkz. ProjectFingerprintScanner, GitleaksSecretScanner).
/// </summary>
public static class FileSystemWalker
{
    public static readonly string[] DefaultIgnoredDirectories =
        ["bin", "obj", ".git", "node_modules", "dist", ".vs", "generated"];

    public static HashSet<string> BuildIgnoreSet(IEnumerable<string>? extraIgnoreRules)
    {
        var ignored = new HashSet<string>(DefaultIgnoredDirectories, StringComparer.OrdinalIgnoreCase);
        if (extraIgnoreRules is not null)
        {
            foreach (var rule in extraIgnoreRules)
            {
                ignored.Add(rule);
            }
        }
        return ignored;
    }

    public static IEnumerable<string> EnumerateFiles(string root, HashSet<string> ignoredDirectories)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();

            // QODR-0176 — SIRALI (ordinal) gezinme: dosya sistemi sırası (NTFS/ext4/overlay/zip çıkarımı) platforma göre değişir; bu da "ilk test projesi"
            // gibi sıraya bağlı çıpa dosyalarını ve dolayısıyla bulguların FilePath'ini makineden makineye değiştiriyordu (ölçümler taşınabilir olsun).
            List<string> subDirectories;
            List<string> filesHere;
            try
            {
                subDirectories = Directory.EnumerateDirectories(current).Order(StringComparer.Ordinal).ToList();
                filesHere = Directory.EnumerateFiles(current).Order(StringComparer.Ordinal).ToList();
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in filesHere)
            {
                yield return file;
            }

            // Yığın LIFO: ters sırada itilir ki küçük adlı klasör önce işlensin (derinlik öncelikli, ordinal sıra).
            foreach (var dir in Enumerable.Reverse(subDirectories))
            {
                var name = Path.GetFileName(dir);
                if (!ignoredDirectories.Contains(name))
                {
                    stack.Push(dir);
                }
            }
        }
    }
}
