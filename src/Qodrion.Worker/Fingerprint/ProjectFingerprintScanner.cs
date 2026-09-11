namespace Qodrion.Worker.Fingerprint;

/// <summary>
/// v6.1 bölüm 14 (ProjectFingerprintJob): .sln/.csproj/web.config/
/// packages.config/Dockerfile tespiti ve basit tech stack çıkarımı.
/// Roslyn/derin semantic analiz kapsamı dışıdır (Sprint 2, RoslynArchitectureAnalyzer).
/// </summary>
public static class ProjectFingerprintScanner
{
    private static readonly string[] DefaultIgnoredDirectories =
        ["bin", "obj", ".git", "node_modules", "dist", ".vs", "generated"];

    public static FingerprintScanResult Scan(string rootPath, IEnumerable<string>? ignoreRules = null)
    {
        if (!Directory.Exists(rootPath))
        {
            return new FingerprintScanResult(false, "PathNotFound", null);
        }

        var ignored = new HashSet<string>(DefaultIgnoredDirectories, StringComparer.OrdinalIgnoreCase);
        if (ignoreRules is not null)
        {
            foreach (var rule in ignoreRules)
            {
                ignored.Add(rule);
            }
        }

        var files = EnumerateFiles(rootPath, ignored).ToList();

        var hasSolutionFile = files.Any(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase));
        var hasCsProj = files.Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        var hasWebConfig = files.Any(f =>
            Path.GetFileName(f).Equals("web.config", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(f).Equals("app.config", StringComparison.OrdinalIgnoreCase));
        var hasPackagesConfig = files.Any(f => Path.GetFileName(f).Equals("packages.config", StringComparison.OrdinalIgnoreCase));
        var hasDockerfile = files.Any(f => Path.GetFileName(f).Equals("Dockerfile", StringComparison.OrdinalIgnoreCase));

        if (!hasSolutionFile && !hasCsProj && !hasWebConfig && !hasPackagesConfig)
        {
            return new FingerprintScanResult(false, "NoRecognizedDotNetProjectFiles", null);
        }

        var projectType = hasPackagesConfig ? "dotnet-legacy" : "dotnet-modern";

        var techStack = new ProjectTechStack(
            hasSolutionFile, hasCsProj, hasWebConfig, hasPackagesConfig, hasDockerfile, projectType);

        return new FingerprintScanResult(true, null, techStack);
    }

    private static IEnumerable<string> EnumerateFiles(string root, HashSet<string> ignoredDirectories)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();

            IEnumerable<string> subDirectories;
            IEnumerable<string> filesHere;
            try
            {
                subDirectories = Directory.EnumerateDirectories(current);
                filesHere = Directory.EnumerateFiles(current);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in filesHere)
            {
                yield return file;
            }

            foreach (var dir in subDirectories)
            {
                var name = Path.GetFileName(dir);
                if (!ignoredDirectories.Contains(name))
                {
                    stack.Push(dir);
                }
            }
        }
    }
}
