using Qodrion.Worker.Analyzers;

namespace Qodrion.Worker.RuleCatalog;

public record RuleDefinition(string RuleId, FindingCategory Category, Severity Severity, string Title);
