namespace Qodrion.Api.Scans;

/// <summary>
/// QODR-0154 — kullanıcı, Proje/Scan formlarına kendi işletim sistemindeki
/// (Windows) gerçek yolu (ör. "C:\PROJECTS\center-service") yazar, ama Api
/// ve Worker container'ları bu yolu yalnızca `docker-compose.yml`'deki
/// `QODRION_SCAN_ROOT:/host-projects:ro` mount'u üzerinden,
/// "/host-projects/center-service" olarak görebilir. Bu sınıf, ham host
/// yolunu mount noktasına göre container-side yola çevirir — böylece
/// kullanıcı hiçbir zaman "/host-projects/..." yazmak zorunda kalmaz.
///
/// QODR-0155 — eski sürüm ham string `StartsWith` karşılaştırması
/// kullanıyordu: (1) "C:/PROJECTS" kökü "C:/PROJECTSFOO" gibi bir KARDEŞ
/// dizini de "altında" sayıyordu (ayraçsız prefix eşleşmesi), (2) girdi
/// zaten `..` segmentleri içeriyorsa (ör. "/host-projects/../etc" veya
/// "C:/PROJECTS/../../etc") bunlar hiç çözümlenmeden mount kökü dışına
/// taşınabiliyordu. Düzeltme: hem girdi hem kök önce segment bazlı olarak
/// kanonikleştirilir (`.`/`..` çözülür), ardından TAM segment listesi
/// karşılaştırılır — ne ayraçsız prefix eşleşmesi ne de `..` ile kök dışına
/// çıkış mümkün olur.
/// </summary>
public static class HostPathResolver
{
    private const string ContainerMountRoot = ScanPathOptions.PrimaryMountPoint;

    /// <summary>Tek kökle çözümleme (geriye dönük uyumlu).</summary>
    public static (bool Ok, string? ResolvedPath, string? Error) Resolve(string? hostRoot, string rawPath) =>
        ResolveInRoots(string.IsNullOrWhiteSpace(hostRoot) ? [] : [new ScanRoot(hostRoot, ContainerMountRoot)], rawPath);

    /// <summary>Birden çok tarama köküyle çözümleme: ilk eşleşen kök kullanılır.</summary>
    public static (bool Ok, string? ResolvedPath, string? Error) ResolveInRoots(IReadOnlyList<ScanRoot> roots, string rawPath)
    {
        if (roots.Count == 0)
        {
            // QODRION_SCAN_ROOT yapılandırılmamış (ör. testler) — yolu olduğu gibi kullan.
            return (true, rawPath, null);
        }

        var (ok, root, relative, error) = Match(roots, rawPath);
        if (!ok || root is null)
        {
            return (false, null, error);
        }

        var resolved = relative!.Length == 0 ? root.MountPoint : $"{root.MountPoint}/{relative}";
        return (true, resolved, null);
    }

    /// <summary>
    /// Yolu hangi tarama köküne ait olduğuna göre eşler: (kök, köke göre göreli '/'-ayraçlı yol).
    /// Zaten container-native bir yol (ör. "/host-projects-2/x") verilmişse `..` çözümlendikten SONRA
    /// hâlâ bir mount noktası altındaysa kabul edilir.
    /// </summary>
    public static (bool Ok, ScanRoot? Root, string? Relative, string? Error) Match(IReadOnlyList<ScanRoot> roots, string rawPath)
    {
        var inputSegments = ResolveSegments(NormalizeSlashes(rawPath));

        foreach (var root in roots)
        {
            var mountSegments = ResolveSegments(root.MountPoint);
            if (SegmentsStartWith(inputSegments, mountSegments, StringComparison.Ordinal))
            {
                return (true, root, string.Join('/', inputSegments.Skip(mountSegments.Count)), null);
            }
        }

        foreach (var root in roots)
        {
            var rootSegments = ResolveSegments(NormalizeSlashes(root.HostRoot));
            if (SegmentsStartWith(inputSegments, rootSegments, StringComparison.OrdinalIgnoreCase))
            {
                return (true, root, string.Join('/', inputSegments.Skip(rootSegments.Count)), null);
            }
        }

        var listed = string.Join(", ", roots.Select(r => $"'{r.HostRoot}'"));
        return (false, null, null,
            $"Path, tanımlı tarama köklerinden (QODRION_SCAN_ROOT: {listed}) birinin altında olmalıdır. Girilen: '{rawPath}'.");
    }

    private static string NormalizeSlashes(string path) => path.Replace('\\', '/');

    /// <summary>
    /// Yolu '/' ile segmentlerine ayırır, "." segmentlerini atlar, ".."
    /// segmentlerini bir önceki segmenti pop ederek çözer. Kökün üstüne
    /// çıkmaya çalışan bir ".." (stack boşken) sessizce yok sayılır —
    /// sonuçtaki segment listesi artık beklenen kök/mount prefix'iyle
    /// eşleşmeyeceğinden, aşağıdaki `SegmentsStartWith` kontrolü bunu zaten
    /// reddeder (ör. "/host-projects/../etc" → ["etc"], "host-projects"
    /// prefix'iyle eşleşmez).
    /// </summary>
    private static List<string> ResolveSegments(string normalizedPath)
    {
        var stack = new List<string>();
        foreach (var segment in normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                continue;
            }

            stack.Add(segment);
        }

        return stack;
    }

    /// <summary>Tam segment eşleşmesi — alt dizgi (substring) eşleşmesi DEĞİL. "PROJECTS" != "PROJECTSFOO".</summary>
    private static bool SegmentsStartWith(IReadOnlyList<string> segments, IReadOnlyList<string> prefix, StringComparison comparison)
    {
        if (segments.Count < prefix.Count)
        {
            return false;
        }

        for (var i = 0; i < prefix.Count; i++)
        {
            if (!string.Equals(segments[i], prefix[i], comparison))
            {
                return false;
            }
        }

        return true;
    }
}
