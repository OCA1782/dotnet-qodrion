using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Qodrion.Worker.Remediation;

public record DryRunValidationResult(bool Success, string? Diagnostics);

/// <summary>
/// Sprint 7 mimari kararı: gerçek bir `dotnet build` ÇALIŞTIRILMAZ (bkz.
/// QODR-0047 plan dokümanı). `.cs` içerik için yalnızca sözdizimi
/// (syntax-only) doğrulaması yapılır — QODR-0011/0017'de kurulan
/// `CSharpSyntaxTree.ParseText` deseninin devamı. Bu, Windows Agent
/// bağımlılığı olmadan (framework-agnostic) çalışmasını sağlar; `.cs`
/// olmayan içerik (örn. Dockerfile) için yalnızca temel
/// well-formedness kontrolü yapılır.
/// </summary>
public static class DryRunValidator
{
    public static DryRunValidationResult Validate(string filePath, string content)
    {
        if (filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateCSharp(content);
        }

        return ValidateWellFormedness(content);
    }

    private static DryRunValidationResult ValidateCSharp(string content)
    {
        var tree = CSharpSyntaxTree.ParseText(content);
        var errors = tree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();

        return errors.Count == 0
            ? new DryRunValidationResult(true, null)
            : new DryRunValidationResult(false, string.Join(Environment.NewLine, errors));
    }

    private static DryRunValidationResult ValidateWellFormedness(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new DryRunValidationResult(false, "Modified content is empty.");
        }

        return new DryRunValidationResult(true, null);
    }
}
