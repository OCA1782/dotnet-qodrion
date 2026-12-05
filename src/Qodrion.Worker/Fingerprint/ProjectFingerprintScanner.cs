using Qodrion.Worker.Common;

namespace Qodrion.Worker.Fingerprint;

/// <summary>
/// v6.1 bölüm 14 (ProjectFingerprintJob): .sln/.csproj/web.config/
/// packages.config/Dockerfile tespiti ve basit tech stack çıkarımı.
/// Roslyn/derin semantic analiz kapsamı dışıdır (Sprint 2, RoslynArchitectureAnalyzer).
/// </summary>
public static class ProjectFingerprintScanner
{
    public static FingerprintScanResult Scan(string rootPath, IEnumerable<string>? ignoreRules = null)
    {
        if (!Directory.Exists(rootPath))
        {
            return new FingerprintScanResult(false, "PathNotFound", null);
        }

        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);
        var files = FileSystemWalker.EnumerateFiles(rootPath, ignored).ToList();

        var hasSolutionFile = files.Any(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase));
        var hasCsProj = files.Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        var hasWebConfig = files.Any(f =>
            Path.GetFileName(f).Equals("web.config", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(f).Equals("app.config", StringComparison.OrdinalIgnoreCase));
        var hasPackagesConfig = files.Any(f => Path.GetFileName(f).Equals("packages.config", StringComparison.OrdinalIgnoreCase));
        var hasDockerfile = files.Any(DockerfileNames.IsDockerfile);

        // QODR-0179 — yalnızca Dockerfile içeren depo (.NET proje dosyası yok) artık reddedilmez: kapsayıcı analizi (Docker kuralları, sır tarama, CI) yapılır.
        var containerOnly = hasDockerfile && !hasSolutionFile && !hasCsProj && !hasWebConfig && !hasPackagesConfig;
        if (!hasSolutionFile && !hasCsProj && !hasWebConfig && !hasPackagesConfig && !hasDockerfile)
        {
            return new FingerprintScanResult(false, "NoRecognizedDotNetProjectFiles", null);
        }

        var projectType = containerOnly ? "container-only" : hasPackagesConfig ? "dotnet-legacy" : "dotnet-modern";

        var techStack = new ProjectTechStack(
            hasSolutionFile, hasCsProj, hasWebConfig, hasPackagesConfig, hasDockerfile, projectType);

        return new FingerprintScanResult(true, null, techStack);
    }
}
