using System.Text.RegularExpressions;

namespace Qodrion.Api.Scans;

public sealed record FolderEntry(string Name, string Path, bool LooksLikeProject);

/// <param name="IsRootList">
/// Birden çok tarama kökü varken en üst düzey: <paramref name="Directories"/> köklerin kendisidir ve
/// <paramref name="Current"/> boştur (bu düzeyde klasör seçilemez).
/// </param>
public sealed record FolderListing(
    string Current,
    string? Parent,
    IReadOnlyList<FolderEntry> Directories,
    bool Truncated,
    bool IsRootList = false);

/// <summary>
/// Web formundaki "Gözat" penceresi için: tarayıcı güvenlik nedeniyle gerçek klasör yolunu
/// veremez, bu yüzden Api, salt-okunur mount edilmiş tarama kökleri (QODRION_SCAN_ROOT, _2.._4)
/// altındaki alt klasörleri listeler ve kullanıcıya HOST yolunu geri verir. Kök dışına çıkış
/// <see cref="HostPathResolver"/> ile engellenir (`..`, kardeş önek vb.); yalnızca tanımlı kökler gezilebilir.
/// </summary>
public static class FolderBrowser
{
    public const int MaxEntries = 500;

    private static readonly HashSet<string> HiddenNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", ".vs", ".idea", "$RECYCLE.BIN", "System Volume Information",
    };

    private static readonly Regex DriveRoot = new(@"^[A-Za-z]:", RegexOptions.Compiled);

    /// <param name="toPhysical">Testler için: container mount noktasını gerçek bir klasöre eşler.</param>
    public static (bool Ok, FolderListing? Listing, string? Error) Browse(
        IReadOnlyList<ScanRoot> roots, string? requestedPath, Func<ScanRoot, string>? toPhysical = null)
    {
        if (roots.Count == 0)
        {
            return (false, null, "Klasör gezgini için QODRION_SCAN_ROOT yapılandırılmalıdır.");
        }

        toPhysical ??= r => r.MountPoint;

        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            if (roots.Count > 1)
            {
                var entries = roots
                    .Select(r => new FolderEntry(Display(r.HostRoot, string.Empty), Display(r.HostRoot, string.Empty), LooksLikeProject(new DirectoryInfo(toPhysical(r)))))
                    .ToList();
                return (true, new FolderListing(string.Empty, null, entries, false, IsRootList: true), null);
            }

            requestedPath = roots[0].HostRoot;
        }

        var (ok, root, relative, error) = HostPathResolver.Match(roots, requestedPath);
        if (!ok || root is null)
        {
            return (false, null, error);
        }

        var physical = relative!.Length == 0
            ? toPhysical(root)
            : Path.Combine(toPhysical(root), relative.Replace('/', Path.DirectorySeparatorChar));

        if (!Directory.Exists(physical))
        {
            return (false, null, $"Klasör bulunamadı: '{requestedPath}'.");
        }

        var directories = new List<FolderEntry>();
        var truncated = false;
        try
        {
            foreach (var dir in new DirectoryInfo(physical).EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (HiddenNames.Contains(dir.Name) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                if (directories.Count >= MaxEntries)
                {
                    truncated = true;
                    break;
                }

                var childRelative = relative.Length == 0 ? dir.Name : $"{relative}/{dir.Name}";
                directories.Add(new FolderEntry(dir.Name, Display(root.HostRoot, childRelative), LooksLikeProject(dir)));
            }
        }
        catch (UnauthorizedAccessException)
        {
            return (false, null, "Klasöre erişim izni yok.");
        }

        var current = Display(root.HostRoot, relative);
        string? parent;
        if (relative.Length > 0)
        {
            var idx = relative.LastIndexOf('/');
            parent = Display(root.HostRoot, idx < 0 ? string.Empty : relative[..idx]);
        }
        else
        {
            // Kök düzeyi: birden çok kök varsa köklerin listesine dön, tek kökte daha yukarı çıkılamaz.
            parent = roots.Count > 1 ? string.Empty : null;
        }

        return (true, new FolderListing(current, parent, directories, truncated), null);
    }

    /// <summary>Host kökü + göreli yol → kullanıcıya gösterilen host yolu (Windows sürücü yolu ise ters eğik çizgiyle).</summary>
    private static string Display(string hostRoot, string relative)
    {
        var root = hostRoot.Replace('\\', '/').TrimEnd('/');
        var full = relative.Length == 0 ? root : $"{root}/{relative.Trim('/')}";
        if (!DriveRoot.IsMatch(root))
        {
            return full;
        }

        // "D:" tek başına sürücüye göreli bir yoldur; sürücü kökü her zaman "D:\" olarak gösterilir.
        return full.Length == 2 ? full + "\\" : full.Replace('/', '\\');
    }

    private static bool LooksLikeProject(DirectoryInfo dir)
    {
        try
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return true;
            }

            return dir.EnumerateFiles().Any(f =>
                f.Extension.Equals(".sln", StringComparison.OrdinalIgnoreCase)
                || f.Extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase)
                || f.Extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                || f.Name.Equals("package.json", StringComparison.OrdinalIgnoreCase)
                || f.Name.StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
