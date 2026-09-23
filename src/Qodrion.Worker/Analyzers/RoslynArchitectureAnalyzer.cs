using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-ARCH-001..005. Teknik karar (QODR-0011/0017): tam
/// `MSBuildWorkspace`/semantic model yerine yalnızca
/// `CSharpSyntaxTree.ParseText` ile syntax-tree seviyesinde, isim/tip
/// deseni tabanlı heuristik tespit. Bu, gerçek semantic analiz kadar
/// kesin değildir; false-positive/negative payı bilinçli olarak kabul
/// edilmiştir (Faz 2'de derinleştirilecek).
/// </summary>
public class RoslynArchitectureAnalyzer : IAnalyzer
{
    public string Name => "RoslynArchitectureAnalyzer";
    public string Version => "1.0.0";

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var csFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            // QODR-0117 — incremental scan: bu döngü (ARCH-001..004) file-local
            // olduğu için filtrelenebilir; aşağıdaki DetectCircularProjectReferences
            // (ARCH-005) İSE her zaman TÜM .csproj dosyalarını tarar — bir
            // döngünün var olup olmadığı, değişmemiş bir dosyanın bile
            // grafikteki konumuna bağlı olabileceğinden hiç filtrelenmez.
            .Where(f => context.ChangedFiles is null || context.ChangedFiles.Contains(f))
            .ToList();

        foreach (var file in csFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeFile(file, findings);
        }

        DetectCircularProjectReferences(context.RootPath, ignored, findings);

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeFile(string file, List<Finding> findings)
    {
        string source;
        try
        {
            source = File.ReadAllText(file);
        }
        catch (IOException)
        {
            return;
        }

        var tree = CSharpSyntaxTree.ParseText(source, path: file);
        var root = tree.GetCompilationUnitRoot();
        var layerHint = GetLayerHint(file, root);

        foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var className = classDecl.Identifier.Text;

            if (className.EndsWith("Controller", StringComparison.Ordinal))
            {
                AnalyzeController(classDecl, file, findings);
            }
        }

        if (layerHint.Contains("Application", StringComparison.OrdinalIgnoreCase))
        {
            AnalyzeApplicationLayer(root, file, findings);
        }

        if (layerHint.Contains("Domain", StringComparison.OrdinalIgnoreCase))
        {
            AnalyzeDomainLayer(root, file, findings);
        }
    }

    private static string GetLayerHint(string file, CompilationUnitSyntax root)
    {
        var namespaceName = root.DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .FirstOrDefault()?.Name.ToString() ?? string.Empty;

        return namespaceName + " " + file;
    }

    private void AnalyzeController(ClassDeclarationSyntax classDecl, string file, List<Finding> findings)
    {
        var hasBusinessLogic = classDecl.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(method =>
            method.DescendantNodes().OfType<IfStatementSyntax>().Count() >= 3
            || method.DescendantNodes().Any(n => n is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax));

        if (hasBusinessLogic)
        {
            findings.Add(CreateFinding("QD-DOTNET-ARCH-001", Severity.High, file,
                $"Controller '{classDecl.Identifier.Text}' içinde business logic (döngü veya 3+ if) tespit edildi."));
        }

        var callsRepositoryDirectly =
            classDecl.DescendantNodes().OfType<VariableDeclarationSyntax>()
                .Any(v => v.Type.ToString().Contains("Repository", StringComparison.Ordinal))
            || classDecl.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString().Contains("Repository", StringComparison.Ordinal))
            || classDecl.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(o => o.Type.ToString().Contains("Repository", StringComparison.Ordinal));

        if (callsRepositoryDirectly)
        {
            findings.Add(CreateFinding("QD-DOTNET-ARCH-002", Severity.High, file,
                $"Controller '{classDecl.Identifier.Text}'dan Repository'ye doğrudan bağımlılık tespit edildi."));
        }
    }

    private void AnalyzeApplicationLayer(CompilationUnitSyntax root, string file, List<Finding> findings)
    {
        var instantiatesInfrastructureConcreteType = root.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Any(o =>
            {
                var typeName = o.Type.ToString();
                return typeName.EndsWith("Repository", StringComparison.Ordinal)
                    || typeName.EndsWith("Context", StringComparison.Ordinal)
                    || typeName.EndsWith("Client", StringComparison.Ordinal);
            });

        if (instantiatesInfrastructureConcreteType)
        {
            findings.Add(CreateFinding("QD-DOTNET-ARCH-003", Severity.Medium, file,
                "Application katmanında Infrastructure concrete class'ının doğrudan örneklendiği tespit edildi."));
        }
    }

    private void AnalyzeDomainLayer(CompilationUnitSyntax root, string file, List<Finding> findings)
    {
        var hasInfrastructureDependency = root.DescendantNodes()
            .OfType<UsingDirectiveSyntax>()
            .Any(u =>
            {
                var name = u.Name?.ToString() ?? string.Empty;
                return name.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase);
            });

        if (hasInfrastructureDependency)
        {
            findings.Add(CreateFinding("QD-DOTNET-ARCH-004", Severity.High, file,
                "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."));
        }
    }

    private void DetectCircularProjectReferences(string rootPath, HashSet<string> ignored, List<Finding> findings)
    {
        var csprojFiles = FileSystemWalker.EnumerateFiles(rootPath, ignored)
            .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .ToList();

        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var csproj in csprojFiles)
        {
            graph[csproj] = GetProjectReferences(csproj);
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reportedCycle = false;

        foreach (var node in graph.Keys)
        {
            if (!reportedCycle && HasCycle(node, graph, visited, stack))
            {
                findings.Add(CreateFinding("QD-DOTNET-ARCH-005", Severity.High, node,
                    "Circular project reference tespit edildi."));
                reportedCycle = true;
            }
        }
    }

    private static bool HasCycle(string node, Dictionary<string, List<string>> graph, HashSet<string> visited, HashSet<string> stack)
    {
        if (stack.Contains(node))
        {
            return true;
        }

        if (visited.Contains(node))
        {
            return false;
        }

        visited.Add(node);
        stack.Add(node);

        if (graph.TryGetValue(node, out var neighbors))
        {
            foreach (var neighbor in neighbors)
            {
                if (graph.ContainsKey(neighbor) && HasCycle(neighbor, graph, visited, stack))
                {
                    return true;
                }
            }
        }

        stack.Remove(node);
        return false;
    }

    private static List<string> GetProjectReferences(string csprojPath)
    {
        var references = new List<string>();
        try
        {
            var doc = System.Xml.Linq.XDocument.Load(csprojPath);
            var directory = Path.GetDirectoryName(csprojPath)!;

            foreach (var reference in doc.Descendants("ProjectReference"))
            {
                var include = (string?)reference.Attribute("Include");
                if (!string.IsNullOrWhiteSpace(include))
                {
                    var resolved = Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar)));
                    references.Add(resolved);
                }
            }
        }
        catch (Exception)
        {
            // ignore malformed csproj
        }

        return references;
    }

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Architecture,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "syntax",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Katman sınırlarını (Controller → Service → Repository) gözden geçirin.");
}
