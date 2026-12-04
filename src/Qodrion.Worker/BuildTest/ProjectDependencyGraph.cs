using System.Xml.Linq;
using Qodrion.Worker.Common;

namespace Qodrion.Worker.BuildTest;

/// <summary>
/// QODR-0173 — gerçek Blast Radius girdisi: .csproj <c>ProjectReference</c> grafından, her (test olmayan) proje için onu
/// doğrudan/dolaylı kullanan proje sayısı. Test projeleri düğüm sayılmaz (üretim kodunu kullanan tüketicidir, "etki alanı"
/// değildir; saymak her kütüphaneyi yapay biçimde şişirirdi).
/// </summary>
public static class ProjectDependencyGraph
{
    private static readonly string[] TestPackageMarkers = ["microsoft.net.test.sdk", "xunit", "nunit", "mstest.testframework", "mstest.testadapter"];

    public static IReadOnlyList<ProjectImpact> Build(string rootPath, IEnumerable<string>? ignoreRules)
    {
        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);
        var projects = new Dictionary<string, (string Name, bool IsTest, List<string> References)>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in FileSystemWalker.EnumerateFiles(rootPath, ignored))
        {
            if (!file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var doc = XDocument.Load(file);
                var references = doc.Descendants()
                    .Where(e => e.Name.LocalName == "ProjectReference")
                    .Select(e => (string?)e.Attribute("Include"))
                    .Where(include => !string.IsNullOrWhiteSpace(include))
                    .Select(include => ResolveReference(file, include!))
                    .ToList();
                projects[Path.GetFullPath(file)] = (Path.GetFileNameWithoutExtension(file), IsTestProject(doc), references);
            }
            catch (System.Xml.XmlException)
            {
                // Bozuk .csproj grafı bozmaz; o proje düğüm olmaz.
            }
        }

        var production = projects.Where(p => !p.Value.IsTest).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Ters kenarlar: kullanılan → kullananlar (yalnızca üretim projeleri arasında).
        var dependentsOf = production.ToDictionary(p => p, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var project in production)
        {
            foreach (var reference in projects[project].References.Where(production.Contains))
            {
                dependentsOf[reference].Add(project);
            }
        }

        return production
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(project => new ProjectImpact(
                Path.GetDirectoryName(project)!,
                projects[project].Name,
                CountTransitive(project, dependentsOf),
                production.Count))
            .ToList();
    }

    private static int CountTransitive(string start, Dictionary<string, List<string>> dependentsOf)
    {
        // Döngüsel referanslar (geçersiz ama olası) sonsuz döngüye sokmaz: ziyaret kümesi.
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            foreach (var next in dependentsOf[queue.Dequeue()])
            {
                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return visited.Count - 1;
    }

    private static string ResolveReference(string csprojFile, string include) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(csprojFile)!, include.Replace('\\', Path.DirectorySeparatorChar)));

    /// <summary>Verilen .csproj bir test projesi mi (IsTestProject=true veya test paketi referansı)? Okunamayan/bozuk dosya için false.</summary>
    public static bool IsTestProjectFile(string csprojPath)
    {
        try
        {
            return IsTestProject(XDocument.Load(csprojPath));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsTestProject(XDocument doc)
    {
        if (doc.Descendants().Any(e => e.Name.LocalName == "IsTestProject" && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return doc.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference")
            .Select(e => ((string?)e.Attribute("Include") ?? string.Empty).ToLowerInvariant())
            .Any(name => TestPackageMarkers.Any(marker => name.StartsWith(marker, StringComparison.Ordinal)));
    }
}
