namespace Qodrion.Api.Scans;

public class ScanPathOptions
{
    public const string SectionName = "Scan";

    /// <summary>
    /// QODRION_SCAN_ROOT'un host (Windows) tarafındaki değeri (ör.
    /// "C:/PROJECTS") — docker-compose.yml'de aynı değer `/host-projects`'e
    /// salt-okunur mount edilir. Boşsa (örn. testlerde, ya da mount
    /// kullanılmayan kurulumlarda) path çeviri yapılmadan olduğu gibi
    /// kullanılır (bkz. `HostPathResolver`).
    /// </summary>
    public string? HostRoot { get; set; }
}
