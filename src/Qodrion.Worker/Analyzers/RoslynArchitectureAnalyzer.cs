using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-ARCH-001..005.
/// QODR-0169 — <b>semantic model</b>: projedeki tüm .cs dosyaları tek bir <see cref="CSharpCompilation"/>'a (BCL başvurularıyla) alınır ve
/// tip kararları isim sonekine değil ÇÖZÜMLENMİŞ simgeye göre verilir. Böylece (ARCH-003) <c>new ValidationContext(...)</c> gibi BCL
/// "…Context" tipleri altyapı sanılmaz, (ARCH-004) kullanılmayan bir <c>using …Infrastructure;</c> ihlal sayılmaz, ama using olmadan tam nitelikli
/// başvuru (<c>MyApp.Infrastructure.Db</c>) yakalanır. Çözümlenemeyen tipler (NuGet başvurusu yok: EF Core, ASP.NET) için eski isim
/// sezgisi KALIR (fail-safe) — bu bulgular <c>EvidenceType="syntax"</c>/Confidence Medium kalır; semantikle doğrulananlar
/// <c>"semantic"</c>/High olur. Compilation oluşturulamazsa (çok büyük depo: &gt; <see cref="MaxSemanticFiles"/> dosya) tamamen eski sezgiye düşülür.
/// Bulgulara artık satır numarası (düğümün konumu) eklenir (AI kanıt dilimi için).
/// </summary>
public class RoslynArchitectureAnalyzer : IAnalyzer
{
    public const int MaxSemanticFiles = 1500;

    public string Name => "RoslynArchitectureAnalyzer";
    public string Version => "2.0.0";

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> FrameworkReferences = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(File.Exists)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList());

    /// <summary>Çözümlenmiş (semantic) dosya bağlamı; <see cref="Model"/> null ise yalnızca syntax (eski sezgi).</summary>
    private sealed record FileUnit(string File, SyntaxTree Tree, CompilationUnitSyntax Root, SemanticModel? Model, Compilation? Compilation);

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

        // Compilation için TÜM dosyalar gerekir (tipler dosyalar arası çözülür); raporlama yalnızca değişen dosyalar için (incremental).
        var allCsFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var reportFiles = allCsFiles.Where(f => context.ChangedFiles is null || context.ChangedFiles.Contains(f)).ToHashSet();

        var units = BuildUnits(allCsFiles, cancellationToken);

        foreach (var unit in units.Where(u => reportFiles.Contains(u.File)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeFile(unit, findings);
        }

        // ARCH-005 her zaman TÜM .csproj dosyalarını tarar (döngü, değişmemiş bir dosyanın grafikteki konumuna da bağlıdır).
        DetectCircularProjectReferences(context.RootPath, ignored, findings);

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static List<FileUnit> BuildUnits(List<string> files, CancellationToken cancellationToken)
    {
        var parsed = new List<(string File, SyntaxTree Tree)>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                parsed.Add((file, CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)));
            }
            catch (IOException)
            {
                // Okunamayan dosya atlanır (eski davranış).
            }
        }

        Compilation? compilation = null;
        if (parsed.Count is > 0 and <= MaxSemanticFiles)
        {
            try
            {
                compilation = CSharpCompilation.Create(
                    "Qodrion.Analysis", parsed.Select(p => p.Tree), FrameworkReferences.Value,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                compilation = null; // semantic kurulamadı → syntax sezgisi
            }
        }

        return parsed
            .Select(p => new FileUnit(p.File, p.Tree, p.Tree.GetCompilationUnitRoot(cancellationToken), compilation?.GetSemanticModel(p.Tree), compilation))
            .ToList();
    }

    private void AnalyzeFile(FileUnit unit, List<Finding> findings)
    {
        var layerHint = GetLayerHint(unit.File, unit.Root);

        foreach (var classDecl in unit.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (classDecl.Identifier.Text.EndsWith("Controller", StringComparison.Ordinal))
            {
                AnalyzeController(unit, classDecl, findings);
            }
        }

        if (layerHint.Contains("Application", StringComparison.OrdinalIgnoreCase))
        {
            AnalyzeApplicationLayer(unit, findings);
        }

        if (layerHint.Contains("Domain", StringComparison.OrdinalIgnoreCase))
        {
            AnalyzeDomainLayer(unit, findings);
        }
    }

    private static string GetLayerHint(string file, CompilationUnitSyntax root)
    {
        var namespaceName = root.DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .FirstOrDefault()?.Name.ToString() ?? string.Empty;

        return namespaceName + " " + file;
    }

    // ------------------------------------------------------------------ tip sınıflandırma (semantic + fail-safe sezgi)

    private enum TypeOrigin { Unresolved, Source, Framework }

    private static (ITypeSymbol? Symbol, TypeOrigin Origin) Resolve(FileUnit unit, SyntaxNode typeNode)
    {
        if (unit.Model is null)
        {
            return (null, TypeOrigin.Unresolved);
        }

        var symbol = unit.Model.GetTypeInfo(typeNode).Type;
        if (symbol is null or { TypeKind: TypeKind.Error })
        {
            return (symbol, TypeOrigin.Unresolved);
        }

        var inSource = symbol.ContainingAssembly is not null
            && SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, unit.Compilation!.Assembly);
        return (symbol, inSource ? TypeOrigin.Source : TypeOrigin.Framework);
    }

    /// <summary>Zincir boyunca (kendisi + temel tipler + arayüzler) ada göre eşleşme: <c>UserRepository : IUserRepository</c>, <c>AppDb : DbContext</c>.</summary>
    private static bool ChainMatches(ITypeSymbol symbol, Func<string, bool> nameMatches)
    {
        for (var t = symbol; t is not null; t = t.BaseType)
        {
            if (nameMatches(t.Name) || t.AllInterfaces.Any(i => nameMatches(i.Name)))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] BclInfrastructure = ["System.Net.Http.HttpClient"];

    /// <returns>(altyapı somut tipi mi, semantikle doğrulandı mı)</returns>
    private static (bool IsInfrastructure, bool Semantic) IsInfrastructureConcrete(FileUnit unit, TypeSyntax typeNode)
    {
        var name = typeNode.ToString();
        var heuristic = name.EndsWith("Repository", StringComparison.Ordinal) || name.EndsWith("Context", StringComparison.Ordinal) || name.EndsWith("Client", StringComparison.Ordinal);
        var (symbol, origin) = Resolve(unit, typeNode);

        return origin switch
        {
            // Çözümlenemedi (NuGet yok: DbContext vb.) → eski isim sezgisi.
            TypeOrigin.Unresolved => (heuristic, false),
            // Projede tanımlı: ad ya da miras/arayüz zinciri Repository/DbContext/…Client ise.
            TypeOrigin.Source => (ChainMatches(symbol!, n => n.EndsWith("Repository", StringComparison.Ordinal) || n.EndsWith("Context", StringComparison.Ordinal) || n.EndsWith("Client", StringComparison.Ordinal)), true),
            // BCL: yalnızca bilinen altyapı istemcileri (HttpClient). ValidationContext vb. değil.
            _ => (BclInfrastructure.Contains(symbol!.ToDisplayString()), true),
        };
    }

    private static (bool IsRepository, bool Semantic) IsRepositoryDependency(FileUnit unit, TypeSyntax typeNode)
    {
        var heuristic = typeNode.ToString().Contains("Repository", StringComparison.Ordinal);
        var (symbol, origin) = Resolve(unit, typeNode);

        return origin switch
        {
            TypeOrigin.Unresolved => (heuristic, false),
            TypeOrigin.Source => (ChainMatches(symbol!, n => n.Contains("Repository", StringComparison.Ordinal)), true),
            _ => (false, true), // BCL tipi repository değildir
        };
    }

    // ------------------------------------------------------------------ kurallar

    private void AnalyzeController(FileUnit unit, ClassDeclarationSyntax classDecl, List<Finding> findings)
    {
        var businessLogicMethod = classDecl.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(method =>
            method.DescendantNodes().OfType<IfStatementSyntax>().Count() >= 3
            || method.DescendantNodes().Any(n => n is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax));

        if (businessLogicMethod is not null)
        {
            findings.Add(CreateFinding("QD-DOTNET-ARCH-001", Severity.High, unit.File, businessLogicMethod.Identifier, semantic: false,
                $"Controller '{classDecl.Identifier.Text}' içinde business logic (döngü veya 3+ if) tespit edildi."));
        }

        var repositoryTypeNodes = classDecl.DescendantNodes().OfType<VariableDeclarationSyntax>().Select(v => v.Type)
            .Concat(classDecl.DescendantNodes().OfType<ParameterSyntax>().Where(p => p.Type is not null).Select(p => p.Type!))
            .Concat(classDecl.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(o => o.Type));

        foreach (var typeNode in repositoryTypeNodes)
        {
            var (isRepository, semantic) = IsRepositoryDependency(unit, typeNode);
            if (isRepository)
            {
                findings.Add(CreateFinding("QD-DOTNET-ARCH-002", Severity.High, unit.File, typeNode, semantic,
                    $"Controller '{classDecl.Identifier.Text}'dan Repository'ye doğrudan bağımlılık tespit edildi."));
                break; // sınıf başına tek bulgu (eski davranış)
            }
        }
    }

    private void AnalyzeApplicationLayer(FileUnit unit, List<Finding> findings)
    {
        foreach (var creation in unit.Root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var (isInfrastructure, semantic) = IsInfrastructureConcrete(unit, creation.Type);
            if (isInfrastructure)
            {
                findings.Add(CreateFinding("QD-DOTNET-ARCH-003", Severity.Medium, unit.File, creation, semantic,
                    "Application katmanında Infrastructure concrete class'ının doğrudan örneklendiği tespit edildi."));
                return; // dosya başına tek bulgu (eski davranış)
            }
        }
    }

    private void AnalyzeDomainLayer(FileUnit unit, List<Finding> findings)
    {
        // 1) using yönergeleri. Projede çözümlenen bir Infrastructure namespace'i yalnızca KULLANILIYORSA ihlaldir; çözümlenemeyenler
        //    (EF Core vb. — NuGet yok) isimle yakalanır (eski davranış).
        foreach (var directive in unit.Root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var name = directive.Name?.ToString() ?? string.Empty;
            if (!name.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) && !name.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var resolved = unit.Model is not null && directive.Name is not null ? unit.Model.GetSymbolInfo(directive.Name).Symbol as INamespaceSymbol : null;
            if (resolved is not null && resolved.Locations.Any(l => l.IsInSource))
            {
                if (UsesNamespace(unit, resolved))
                {
                    findings.Add(CreateFinding("QD-DOTNET-ARCH-004", Severity.High, unit.File, directive, semantic: true,
                        "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."));
                    return;
                }

                continue; // kullanılmayan using: ihlal değil (semantic ile elendi)
            }

            findings.Add(CreateFinding("QD-DOTNET-ARCH-004", Severity.High, unit.File, directive, semantic: false,
                "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."));
            return;
        }

        // 2) using olmadan, tam nitelikli başvuru: projedeki bir Infrastructure tipine doğrudan erişim.
        if (unit.Model is null)
        {
            return;
        }

        foreach (var identifier in unit.Root.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            var symbol = unit.Model.GetSymbolInfo(identifier).Symbol;
            if (symbol is INamedTypeSymbol type
                && type.Locations.Any(l => l.IsInSource)
                && type.ContainingNamespace.ToDisplayString().Contains("Infrastructure", StringComparison.OrdinalIgnoreCase)
                && !unit.Root.Usings.Any(u => u.Name?.ToString().Contains("Infrastructure", StringComparison.OrdinalIgnoreCase) == true))
            {
                findings.Add(CreateFinding("QD-DOTNET-ARCH-004", Severity.High, unit.File, identifier, semantic: true,
                    "Domain katmanında EF Core/Infrastructure bağımlılığı tespit edildi."));
                return;
            }
        }
    }

    private static bool UsesNamespace(FileUnit unit, INamespaceSymbol ns) =>
        unit.Root.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
        {
            var symbol = unit.Model!.GetSymbolInfo(id).Symbol;
            return symbol is not null && symbol is not INamespaceSymbol
                && SymbolEqualityComparer.Default.Equals(symbol.ContainingNamespace, ns);
        });

    // ------------------------------------------------------------------ ARCH-005 (proje referans döngüsü)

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
                findings.Add(CreateFinding("QD-DOTNET-ARCH-005", Severity.High, node, null, semantic: false,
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

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, SyntaxNodeOrToken? at, bool semantic, string title)
    {
        int? line = null;
        if (at is { } node)
        {
            line = node.GetLocation()?.GetLineSpan().StartLinePosition.Line + 1;
        }

        return new Finding(
            RuleId: ruleId,
            Title: title,
            Category: FindingCategory.Architecture,
            Severity: severity,
            Confidence: semantic ? Confidence.High : Confidence.Medium,
            FilePath: filePath,
            LineStart: line,
            LineEnd: line,
            EvidenceType: semantic ? "semantic" : "syntax",
            EvidenceHash: null,
            AnalyzerName: Name,
            AnalyzerVersion: Version,
            RemediationHint: "Katman sınırlarını (Controller → Service → Repository) gözden geçirin.");
    }
}
