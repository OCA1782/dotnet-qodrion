using System.Text;
using System.Text.RegularExpressions;
using Qodrion.Worker.Messaging;

namespace Qodrion.Worker.Remediation;

public record PatchTemplateResult(bool Success, string? DiffText, string? ErrorMessage, string? ModifiedFilePath, string? ModifiedContent);

/// <summary>
/// v6.1 bölüm 11 — 3 deterministic/statik remediation şablonu (bkz.
/// QODR-0047/0048 kapsam daraltması). Gerçek dosyaya yalnızca Worker'da
/// erişilebildiği için (QODR-0008 sınırı) bu sınıf `rootPath` altındaki
/// gerçek dosyaları okur; hiçbir dosya bu sınıf tarafından diske
/// yazılmaz (yalnızca bellekte değiştirilmiş içerik + diff metni
/// üretilir — gerçek yazma işlemi kullanıcı onayı sonrası, bu sprint
/// kapsamı dışındadır).
/// </summary>
public static partial class PatchTemplateRegistry
{
    public const string SecretPlaceholderTemplate = "SecretPlaceholder";
    public const string DockerfileUserTemplate = "DockerfileUser";
    public const string TestSkeletonTemplate = "TestSkeleton";

    public static PatchTemplateResult Apply(string rootPath, RemediationFindingInfo finding) => finding.TemplateKey switch
    {
        SecretPlaceholderTemplate => ApplySecretPlaceholder(rootPath, finding),
        DockerfileUserTemplate => ApplyDockerfileUser(rootPath, finding),
        TestSkeletonTemplate => ApplyTestSkeleton(rootPath, finding),
        _ => new PatchTemplateResult(false, null, $"Unknown template: {finding.TemplateKey}", null, null),
    };

    private static PatchTemplateResult ApplySecretPlaceholder(string rootPath, RemediationFindingInfo finding)
    {
        var fullPath = Path.Combine(rootPath, finding.FilePath);
        if (!File.Exists(fullPath) || finding.LineStart is null)
        {
            return new PatchTemplateResult(false, null, "File or line information not found.", null, null);
        }

        var lines = File.ReadAllLines(fullPath);
        var lineIndex = finding.LineStart.Value - 1;
        if (lineIndex < 0 || lineIndex >= lines.Length)
        {
            return new PatchTemplateResult(false, null, "LineStart out of range.", null, null);
        }

        var originalLine = lines[lineIndex];
        var stringLiteralMatch = StringLiteralPattern().Match(originalLine);
        if (!stringLiteralMatch.Success)
        {
            return new PatchTemplateResult(false, null, "No string literal found on the offending line.", null, null);
        }

        var envVarName = DeriveEnvVarName(originalLine);
        var newLine = originalLine
            .Remove(stringLiteralMatch.Index, stringLiteralMatch.Length)
            .Insert(stringLiteralMatch.Index, $"Environment.GetEnvironmentVariable(\"{envVarName}\")");

        var modifiedLines = (string[])lines.Clone();
        modifiedLines[lineIndex] = newLine;
        var modifiedContent = string.Join('\n', modifiedLines);

        var diff = BuildSingleLineDiff(finding.FilePath, lineIndex + 1, originalLine, newLine);
        return new PatchTemplateResult(true, diff, null, finding.FilePath, modifiedContent);
    }

    private static string DeriveEnvVarName(string line)
    {
        var identifierMatch = IdentifierBeforeAssignmentPattern().Match(line);
        var name = identifierMatch.Success ? identifierMatch.Groups["name"].Value : "value";
        return ToSnakeCaseUpper(name);
    }

    private static string ToSnakeCaseUpper(string identifier)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < identifier.Length; i++)
        {
            var c = identifier[i];
            if (char.IsUpper(c) && i > 0)
            {
                sb.Append('_');
            }
            sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    private static PatchTemplateResult ApplyDockerfileUser(string rootPath, RemediationFindingInfo finding)
    {
        var fullPath = Path.Combine(rootPath, finding.FilePath);
        if (!File.Exists(fullPath))
        {
            return new PatchTemplateResult(false, null, "Dockerfile not found.", null, null);
        }

        var lines = File.ReadAllLines(fullPath).ToList();
        var lastFromIndex = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith("FROM", StringComparison.OrdinalIgnoreCase))
            {
                lastFromIndex = i;
            }
        }

        if (lastFromIndex < 0)
        {
            return new PatchTemplateResult(false, null, "No FROM instruction found.", null, null);
        }

        const string userLine = "USER app";
        lines.Insert(lastFromIndex + 1, userLine);
        var modifiedContent = string.Join('\n', lines);

        var diff = BuildInsertionDiff(finding.FilePath, lastFromIndex + 2, userLine);
        return new PatchTemplateResult(true, diff, null, finding.FilePath, modifiedContent);
    }

    private static PatchTemplateResult ApplyTestSkeleton(string rootPath, RemediationFindingInfo finding)
    {
        var fullPath = Path.Combine(rootPath, finding.FilePath);
        if (!File.Exists(fullPath))
        {
            return new PatchTemplateResult(false, null, "Source file not found.", null, null);
        }

        var content = File.ReadAllText(fullPath);
        var classMatch = ClassNamePattern().Match(content);
        if (!classMatch.Success)
        {
            return new PatchTemplateResult(false, null, "No class declaration found in source file.", null, null);
        }

        var namespaceMatch = NamespacePattern().Match(content);
        var ns = namespaceMatch.Success ? namespaceMatch.Groups["name"].Value : "Generated";
        var className = classMatch.Groups["name"].Value;
        var testClassName = $"{className}Tests";
        var directory = Path.GetDirectoryName(finding.FilePath) ?? string.Empty;
        var testFilePath = (directory.Length > 0 ? $"{directory}/{testClassName}.cs" : $"{testClassName}.cs")
            .Replace('\\', '/');

        var testContent =
            "using Xunit;\n" +
            "\n" +
            $"namespace {ns}.Tests;\n" +
            "\n" +
            $"public class {testClassName}\n" +
            "{\n" +
            "    [Fact]\n" +
            $"    public void TODO_AddTestCoverageFor_{className}()\n" +
            "    {\n" +
            $"        // TODO: implement test coverage for {className}.\n" +
            "        Assert.True(true);\n" +
            "    }\n" +
            "}\n";

        var diff = BuildNewFileDiff(testFilePath, testContent);
        return new PatchTemplateResult(true, diff, null, testFilePath, testContent);
    }

    private static string BuildSingleLineDiff(string filePath, int lineNumber, string oldLine, string newLine) =>
        $"""
        --- a/{filePath}
        +++ b/{filePath}
        @@ -{lineNumber},1 +{lineNumber},1 @@
        -{oldLine}
        +{newLine}
        """;

    private static string BuildInsertionDiff(string filePath, int lineNumber, string insertedLine) =>
        $"""
        --- a/{filePath}
        +++ b/{filePath}
        @@ -{lineNumber - 1},0 +{lineNumber},1 @@
        +{insertedLine}
        """;

    private static string BuildNewFileDiff(string filePath, string content)
    {
        var sb = new StringBuilder();
        sb.AppendLine("--- /dev/null");
        sb.AppendLine($"+++ b/{filePath}");
        foreach (var line in content.Split('\n'))
        {
            sb.AppendLine($"+{line}");
        }
        return sb.ToString();
    }

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex StringLiteralPattern();

    [GeneratedRegex(@"(?<name>\w+)\s*=\s*""")]
    private static partial Regex IdentifierBeforeAssignmentPattern();

    [GeneratedRegex(@"class\s+(?<name>\w+)")]
    private static partial Regex ClassNamePattern();

    [GeneratedRegex(@"namespace\s+(?<name>[\w.]+)")]
    private static partial Regex NamespacePattern();
}
