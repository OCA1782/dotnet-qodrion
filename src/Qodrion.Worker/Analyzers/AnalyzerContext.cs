using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

public record AnalyzerContext(string RootPath, ProjectTechStack TechStack, IReadOnlyList<string> IgnoreRules);
