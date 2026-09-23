using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QODR-0117 — `ChangedFiles` null ise (varsayılan, tam tarama) hiçbir
/// analyzer davranışını değiştirmez. Null değilse, dosya-bazında
/// filtreleme yapabilen analyzer'lar (bkz. her birinin kendi dosyası)
/// yalnızca bu kümedeki dosyaları işler; whole-project analyzer'lar
/// (`NuGetDependencyAnalyzer`, `TestDiscoveryAnalyzer`) bunu kasıtlı
/// olarak görmezden gelir.
/// </summary>
public record AnalyzerContext(
    string RootPath, ProjectTechStack TechStack, IReadOnlyList<string> IgnoreRules, IReadOnlySet<string>? ChangedFiles = null);
