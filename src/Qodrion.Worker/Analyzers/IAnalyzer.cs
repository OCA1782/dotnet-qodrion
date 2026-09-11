using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// v6.1 bölüm 6 — Analyzer Adapter Contract. `CanAnalyze`, v6.1'deki
/// "ProjectFingerprint" kavramına karşılık gelen <see cref="ProjectTechStack"/>
/// ile beslenir (QODR-0008'de üretilen tür; ayrı bir tip icat edilmedi).
/// </summary>
public interface IAnalyzer
{
    string Name { get; }
    string Version { get; }

    bool CanAnalyze(ProjectTechStack techStack);

    Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken);
}
