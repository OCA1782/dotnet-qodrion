namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QODR-0112 — canlı OSV.dev sorgusu bilinçli olarak opt-in
/// (varsayılan kapalı): Qodrion'un "local-first" ilkesiyle tutarlı,
/// bir scan'in başarısı asla internet bağlantısına bağımlı olmamalı.
/// Kapalıyken `NuGetDependencyAnalyzer` yalnızca mevcut statik listeyi
/// kullanır (davranış değişmez).
/// </summary>
public class CveLookupOptions
{
    public const string SectionName = "CveLookup";

    public bool Enabled { get; set; }
    public int TimeoutSeconds { get; set; } = 10;
}
