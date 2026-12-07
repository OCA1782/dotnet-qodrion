namespace Qodrion.Api.Scans;

/// <summary>Bir tarama kökü: host (Windows) yolu ve container'daki salt-okunur mount noktası.</summary>
public sealed record ScanRoot(string HostRoot, string MountPoint);

public class ScanPathOptions
{
    public const string SectionName = "Scan";
    public const string PrimaryMountPoint = "/host-projects";

    /// <summary>
    /// QODRION_SCAN_ROOT'un host (Windows) tarafındaki değeri (ör.
    /// "C:/PROJECTS") — docker-compose.yml'de aynı değer `/host-projects`'e
    /// salt-okunur mount edilir. Boşsa (örn. testlerde, ya da mount
    /// kullanılmayan kurulumlarda) path çeviri yapılmadan olduğu gibi
    /// kullanılır (bkz. `HostPathResolver`).
    /// </summary>
    public string? HostRoot { get; set; }

    /// <summary>
    /// QODR-0182 — ek tarama kökleri (QODRION_SCAN_ROOT_2..4). docker-compose.yml bunları sırasıyla
    /// `/host-projects-2..4`'e salt-okunur mount eder; yalnızca verilen klasörler erişilebilir olur.
    /// </summary>
    public string? HostRoot2 { get; set; }

    public string? HostRoot3 { get; set; }

    public string? HostRoot4 { get; set; }

    /// <summary>Yapılandırılmış tüm tarama kökleri (boş olanlar atlanır).</summary>
    public IReadOnlyList<ScanRoot> Roots()
    {
        var roots = new List<ScanRoot>();
        void Add(string? host, string mount)
        {
            if (!string.IsNullOrWhiteSpace(host))
            {
                roots.Add(new ScanRoot(host, mount));
            }
        }

        Add(HostRoot, PrimaryMountPoint);
        Add(HostRoot2, PrimaryMountPoint + "-2");
        Add(HostRoot3, PrimaryMountPoint + "-3");
        Add(HostRoot4, PrimaryMountPoint + "-4");
        return roots;
    }
}
