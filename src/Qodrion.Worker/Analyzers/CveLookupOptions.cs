namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QODR-0112 → QODR-0169: canlı OSV.dev sorgusu artık VARSAYILAN AÇIK (opt-out: <c>CveLookup__Enabled=false</c>). Taramanın başarısı
/// internete bağlı değildir: sorgu fail-open'dır ve sonuçlar diskte önbelleklenir (<see cref="CachingOsvVulnerabilityClient"/>; ağ yoksa eski
/// kayıt kullanılır). GİZLİLİK: osv.dev'e yalnızca paket kimliği + sürüm gönderilir (kod/sır/proje adı yok). Kapalıyken
/// `NuGetDependencyAnalyzer` yalnızca statik listeyi kullanır.
/// </summary>
public class CveLookupOptions
{
    public const string SectionName = "CveLookup";

    public bool Enabled { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Önbellek klasörü; boşsa sistem temp'i altında <c>qodrion-osv-cache</c>. Kapsayıcıda kalıcı bir birim bağlayın.</summary>
    public string? CacheDirectory { get; set; }

    public int CacheTtlHours { get; set; } = 24;

    /// <summary>Seçeneklerden (ağ + önbellek) OSV istemcisini kurar; hem DI hem izole analyzer çocuğu aynı yolu kullanır.</summary>
    public IOsvVulnerabilityClient CreateClient(HttpClient httpClient) =>
        new CachingOsvVulnerabilityClient(
            new OsvVulnerabilityClient(httpClient),
            string.IsNullOrWhiteSpace(CacheDirectory) ? CachingOsvVulnerabilityClient.DefaultDirectory : CacheDirectory,
            TimeSpan.FromHours(Math.Max(1, CacheTtlHours)));
}
