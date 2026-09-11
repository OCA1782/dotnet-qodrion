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

            IEnumerable<string> subDirectories;
            IEnumerable<string> filesHere;
            try
            {
                subDirectories = Directory.EnumerateDirectories(current);
                filesHere = Directory.EnumerateFiles(current);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in filesHere)
            {
                yield return file;
            }

            foreach (var dir in subDirectories)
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
