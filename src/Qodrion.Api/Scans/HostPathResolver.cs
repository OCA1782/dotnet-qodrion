namespace Qodrion.Api.Scans;

/// <summary>
/// QODR-0154 — kullanıcı, Proje/Scan formlarına kendi işletim sistemindeki
/// (Windows) gerçek yolu (ör. "C:\PROJECTS\center-service") yazar, ama Api
/// ve Worker container'ları bu yolu yalnızca `docker-compose.yml`'deki
/// `QODRION_SCAN_ROOT:/host-projects:ro` mount'u üzerinden,
/// "/host-projects/center-service" olarak görebilir. Bu sınıf, ham host
/// yolunu mount noktasına göre container-side yola çevirir — böylece
/// kullanıcı hiçbir zaman "/host-projects/..." yazmak zorunda kalmaz.
/// </summary>
public static class HostPathResolver
{
    private const string ContainerMountRoot = "/host-projects";

    public static (bool Ok, string? ResolvedPath, string? Error) Resolve(string? hostRoot, string rawPath)
    {
        var normalizedInput = NormalizeSlashes(rawPath);

        // Zaten container-native bir yol verilmişse (ileri düzey kullanım), olduğu gibi kullan.
        if (normalizedInput.StartsWith(ContainerMountRoot, StringComparison.Ordinal))
        {
            return (true, normalizedInput, null);
        }

        if (string.IsNullOrWhiteSpace(hostRoot))
        {
            // QODRION_SCAN_ROOT yapılandırılmamış (ör. testler) — yolu olduğu gibi kullan.
            return (true, rawPath, null);
        }

        var normalizedRoot = NormalizeSlashes(hostRoot).TrimEnd('/');
        if (!normalizedInput.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null,
                $"Path, QODRION_SCAN_ROOT ('{hostRoot}') altında olmalıdır. Girilen: '{rawPath}'.");
        }

        var relative = normalizedInput[normalizedRoot.Length..].TrimStart('/');
        var resolved = relative.Length == 0 ? ContainerMountRoot : $"{ContainerMountRoot}/{relative}";
        return (true, resolved, null);
    }

    private static string NormalizeSlashes(string path) => path.Replace('\\', '/');
}
