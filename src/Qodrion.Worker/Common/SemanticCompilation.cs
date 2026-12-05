using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Qodrion.Worker.Common;

/// <summary>QODR-0177 — analizörlerin ortak "semantic" derleme kurulumu (BCL başvuruları; NuGet başvurusu yok → üçüncü taraf tipler çözümlenmez, fail-safe).</summary>
public static class SemanticCompilation
{
    /// <summary>Bunun üstünde tek derleme yerine dosya başına derleme (bellek/süre koruması).</summary>
    public const int MaxSharedFiles = 1500;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> FrameworkReferences = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(File.Exists)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList());

    public static CSharpCompilation Create(IEnumerable<SyntaxTree> trees) =>
        CSharpCompilation.Create(
            "Qodrion.Analysis", trees, FrameworkReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    public static List<SyntaxTree> Parse(IEnumerable<string> files, CancellationToken cancellationToken)
    {
        var trees = new List<SyntaxTree>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file));
            }
            catch (IOException)
            {
                // Okunamayan dosya atlanır.
            }
        }

        return trees;
    }
}
