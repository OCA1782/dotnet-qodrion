using System.Text.RegularExpressions;

namespace Qodrion.Api.Scans;

public sealed record FolderEntry(string Name, string Path, bool LooksLikeProject);

public sealed record FolderListing(
    string Root,
    string Current,
    string? Parent,
    IReadOnlyList<FolderEntry> Directories,
    bool Truncated);

/// <summary>
/// Web formundaki "Gözat" penceresi için: tarayıcı güvenlik nedeniyle gerçek klasör yolunu
/// veremez, bu yüzden Api, salt-okunur mount edilmiş tarama kökü (QODRION_SCAN_ROOT →
/// /host-projects) altındaki alt klasörleri listeler ve kullanıcıya HOST yolunu geri verir.
/// Kök dışına çıkış <see cref="HostPathResolver"/> ile engellenir (`..`, kardeş önek vb.).
/// </summary>
public static class FolderBrowser
{
    public const int MaxEntries = 500;
    private const string DefaultMountRoot = "/host-projects";

    private static readonly HashSet<string> HiddenNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", ".vs", ".idea", "$RECYCLE.BIN", "System Volume Information",
    };

    private static readonly Regex DriveRoot = new(@"^[A-Za-z]:", RegexOptions.Compiled);

    public static (bool Ok, FolderListing? Listing, string? Error) Browse(
        string? hostRoot, string? requestedPath, string mountRoot = DefaultMountRoot)
    {
        if (string.IsNullOrWhiteSpace(hostRoot))
        {
            return (false, null, "Klasör gezgini için QODRION_SCAN_ROOT yapılandırılmalıdır.");
        }

        var rootDisplay = ToDisplay(hostRoot, hostRoot);
        var target = string.IsNullOrWhiteSpace(requestedPath) ? hostRoot : requestedPath;
        var (ok, resolved, error) = HostPathResolver.Resolve(hostRoot, target);
        if (!ok || resolved is null)
        {
            return (false, null, error);
        }

        // Çözümlenen yol container tarafında /host-projects... biçimindedir; testlerde mountRoot değiştirilebilir.
        var relative = resolved.StartsWith(DefaultMountRoot, StringComparison.Ordinal)
            ? resolved[DefaultMountRoot.Length..].Trim('/')
            : string.Empty;
        var physical = relative.Length == 0 ? mountRoot : Path.Combine(mountRoot, relative.Replace('/', Path.DirectorySeparatorChar));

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
                directories.Add(new FolderEntry(dir.Name, ToDisplay(hostRoot, childRelative, relative: true), LooksLikeProject(dir)));
            }
        }
        catch (UnauthorizedAccessException)
        {
            return (false, null, "Klasöre erişim izni yok.");
        }

        var current = relative.Length == 0 ? rootDisplay : ToDisplay(hostRoot, relative, relative: true);
        string? parent = null;
        if (relative.Length > 0)
        {
            var idx = relative.LastIndexOf('/');
            parent = idx < 0 ? rootDisplay : ToDisplay(hostRoot, relative[..idx], relative: true);
        }

        return (true, new FolderListing(rootDisplay, current, parent, directories, truncated), null);
    }

    private static string ToDisplay(string hostRoot, string value, bool relative = false)
    {
        var root = hostRoot.Replace('\\', '/').TrimEnd('/');
        var full = relative ? $"{root}/{value.Trim('/')}" : root;
        return DriveRoot.IsMatch(root) ? full.Replace('/', '\\') : full;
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
