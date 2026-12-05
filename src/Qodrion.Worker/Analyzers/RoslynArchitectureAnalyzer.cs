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
    public string Version => "2.1.0";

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
            if (IsControllerLike(classDecl))
            {
                AnalyzeController(unit, classDecl, findings);
            }
        }

        if (layerHint.Contains("Application", StringComparison.OrdinalIgnoreCase) || HasLayerSegment(layerHint, ApplicationSegments))
        {
            AnalyzeApplicationLayer(unit, findings);
        }

        if (layerHint.Contains("Domain", StringComparison.OrdinalIgnoreCase) || HasLayerSegment(layerHint, DomainSegments))
        {
            AnalyzeDomainLayer(unit, findings);
        }
    }

    // QODR-0179 — katman tahmini yalnızca "Application"/"Domain" alt dizgisine bağlıydı; klasör/ad uzayı SEGMENTİ olarak yaygın eşanlamlılar da sayılır
    // (Services/UseCases/Business ↔ Application; Entities/Models ↔ Domain). Segment eşitliği (alt dizgi değil): "Microservices" ≠ "Services".
    private static readonly string[] ApplicationSegments = ["UseCases", "UseCase", "Services", "Business", "BusinessLogic"];
    private static readonly string[] DomainSegments = ["Entities", "Entity", "Models", "Model"];

    private static bool HasLayerSegment(string layerHint, string[] segments) =>
        layerHint.Split(['.', '/', '\\', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Any(part => segments.Any(s => part.Equals(s, StringComparison.OrdinalIgnoreCase)))
        && !layerHint.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ad "Controller" ile bitmeyen ama <c>ControllerBase</c>/<c>Controller</c>'dan türeyen ya da <c>[ApiController]</c> taşıyan sınıflar da denetleyicidir.</summary>
    private static bool IsControllerLike(ClassDeclarationSyntax classDecl) =>
        classDecl.Identifier.Text.EndsWith("Controller", StringComparison.Ordinal)
        || (classDecl.BaseList?.Types.Any(t => t.Type.ToString() is "Controller" or "ControllerBase" or "Microsoft.AspNetCore.Mvc.ControllerBase") ?? false)
        || classDecl.AttributeLists.SelectMany(a => a.Attributes).Any(a => a.Name.ToString() is "ApiController" or "ApiControllerAttribute");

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

    /// <summary>
    /// ARCH-005 — proje referans döngüleri. QODR-0179: (1) Tarjan ile TÜM bağımsız döngüler (güçlü bağlantılı bileşenler) raporlanır — eskiden yalnızca ilk bulunan;
    /// (2) <c>Directory.Build.props/targets</c> içindeki <c>ProjectReference</c>'lar ilgili projelere eklenir (koşullu <c>MSBuildProjectName</c> eşleşmesi desteklenir;
    /// çözümlenemeyen koşullar muhafazakâr olarak "uygulanır"). Döngü başına bir bulgu; çıpa = döngüdeki ad sırasıyla ilk proje.
    /// </summary>
    private void DetectCircularProjectReferences(string rootPath, HashSet<string> ignored, List<Finding> findings)
    {
        var allFiles = FileSystemWalker.EnumerateFiles(rootPath, ignored).ToList();
        var csprojFiles = allFiles
            .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .ToList();
        var buildProps = allFiles
            .Where(f => Path.GetFileName(f).Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)
                     || Path.GetFileName(f).Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .ToList();

        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var csproj in csprojFiles)
        {
            var projectDir = Path.GetDirectoryName(csproj)!;
            var references = GetProjectReferences(csproj, projectName: null);
            foreach (var props in buildProps.Where(p => IsAncestorOf(Path.GetDirectoryName(p)!, projectDir)))
            {
                references.AddRange(GetProjectReferences(props, Path.GetFileNameWithoutExtension(csproj)));
            }

            graph[csproj] = references;
        }

        foreach (var component in StronglyConnectedComponents(graph).Where(c => c.Count > 1 || graph[c[0]].Contains(c[0], StringComparer.OrdinalIgnoreCase)))
        {
            var anchor = component.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).First();
            findings.Add(CreateFinding("QD-DOTNET-ARCH-005", Severity.High, anchor, null, semantic: false,
                component.Count > 1
                    ? $"Circular project reference tespit edildi ({component.Count} proje: {string.Join(" ↔ ", component.Select(Path.GetFileNameWithoutExtension).Order(StringComparer.OrdinalIgnoreCase))})."
                    : "Circular project reference tespit edildi (proje kendine referans veriyor)."));
        }
    }

    private static bool IsAncestorOf(string ancestorDir, string dir) =>
        Path.GetRelativePath(ancestorDir, dir) is var relative && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);

    /// <summary>Tarjan algoritması (yinelemesiz değil ama proje grafı küçüktür; özyineleme derinliği proje sayısıyla sınırlı).</summary>
    private static List<List<string>> StronglyConnectedComponents(Dictionary<string, List<string>> graph)
    {
        var index = 0;
        var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lowlinks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        var result = new List<List<string>>();

        void Visit(string node)
        {
            indexes[node] = lowlinks[node] = index++;
            stack.Push(node);
            onStack.Add(node);

            foreach (var next in graph[node].Where(graph.ContainsKey))
            {
                if (!indexes.ContainsKey(next))
                {
                    Visit(next);
                    lowlinks[node] = Math.Min(lowlinks[node], lowlinks[next]);
                }
                else if (onStack.Contains(next))
                {
                    lowlinks[node] = Math.Min(lowlinks[node], indexes[next]);
                }
            }

            if (lowlinks[node] == indexes[node])
            {
                var component = new List<string>();
                string member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(member);
                }
                while (!member.Equals(node, StringComparison.OrdinalIgnoreCase));

                result.Add(component);
            }
        }

        foreach (var node in graph.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!indexes.ContainsKey(node))
            {
                Visit(node);
            }
        }

        return result;
    }

    /// <summary><paramref name="projectName"/> verilirse (Directory.Build.* dosyaları), <c>Condition</c>'daki <c>MSBuildProjectName == 'X'</c> yalnızca o projeye uygulanır.</summary>
    private static List<string> GetProjectReferences(string filePath, string? projectName)
    {
        var references = new List<string>();
        try
        {
            var doc = System.Xml.Linq.XDocument.Load(filePath);
            var directory = Path.GetDirectoryName(filePath)!;

            foreach (var reference in doc.DescendantsLocal("ProjectReference"))
            {
                if (projectName is not null && !ConditionAppliesTo(reference, projectName))
                {
                    continue;
                }

                var include = (string?)reference.Attribute("Include");
                if (!string.IsNullOrWhiteSpace(include))
                {
                    // MSBuild özelliklerini (örn. $(MSBuildThisFileDirectory)) bilinenlerle çöz.
                    var expanded = include
                        .Replace("$(MSBuildThisFileDirectory)", directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        .Replace("$(MSBuildProjectDirectory)", directory, StringComparison.OrdinalIgnoreCase)
                        .Replace('\\', Path.DirectorySeparatorChar);
                    references.Add(Path.GetFullPath(Path.Combine(directory, expanded)));
                }
            }
        }
        catch (Exception)
        {
            // ignore malformed csproj
        }

        return references;
    }

    private static bool ConditionAppliesTo(System.Xml.Linq.XElement reference, string projectName)
    {
        foreach (var element in reference.AncestorsAndSelf())
        {
            var condition = (string?)element.Attribute("Condition");
            if (condition is null)
            {
                continue;
            }

            var match = System.Text.RegularExpressions.Regex.Match(condition, @"\$\(MSBuildProjectName\)'\s*==\s*'([^']+)'");
            if (match.Success && !match.Groups[1].Value.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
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
