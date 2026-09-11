using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class ProjectFingerprintScannerTests
{
    [Fact]
    public void Scan_NonExistentPath_ReturnsUnsupported()
    {
        var result = ProjectFingerprintScanner.Scan(@"C:\this\does\not\exist\qodrion-xyz");

        Assert.False(result.Supported);
        Assert.Equal("PathNotFound", result.Reason);
        Assert.Null(result.TechStack);
    }

    [Fact]
    public void Scan_EmptyFolder_ReturnsUnsupported()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            var result = ProjectFingerprintScanner.Scan(dir.FullName);

            Assert.False(result.Supported);
            Assert.Equal("NoRecognizedDotNetProjectFiles", result.Reason);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Scan_ModernDotNetProject_DetectsCorrectly()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "MyApp.sln"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "MyApp.csproj"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"), "");

            var result = ProjectFingerprintScanner.Scan(dir.FullName);

            Assert.True(result.Supported);
            Assert.NotNull(result.TechStack);
            Assert.True(result.TechStack!.HasSolutionFile);
            Assert.True(result.TechStack.HasCsProj);
            Assert.True(result.TechStack.HasDockerfile);
            Assert.False(result.TechStack.HasPackagesConfig);
            Assert.Equal("dotnet-modern", result.TechStack.ProjectType);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Scan_LegacyDotNetProject_DetectsCorrectly()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Legacy.csproj"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "web.config"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "packages.config"), "");

            var result = ProjectFingerprintScanner.Scan(dir.FullName);

            Assert.True(result.Supported);
            Assert.Equal("dotnet-legacy", result.TechStack!.ProjectType);
            Assert.True(result.TechStack.HasWebConfig);
            Assert.True(result.TechStack.HasPackagesConfig);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Scan_IgnoresDefaultAndCustomIgnoreDirectories()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            // Yalnızca varsayılan (bin) ve özel (vendor) yok sayılan dizinlerde
            // proje dosyası var; kökte hiçbir tanınan dosya yok. Doğru
            // çalışan bir scanner bunu "desteklenmiyor" olarak raporlamalı.
            var binDir = Directory.CreateDirectory(Path.Combine(dir.FullName, "bin"));
            File.WriteAllText(Path.Combine(binDir.FullName, "Ignored.csproj"), "");

            var customIgnored = Directory.CreateDirectory(Path.Combine(dir.FullName, "vendor"));
            File.WriteAllText(Path.Combine(customIgnored.FullName, "AlsoIgnored.csproj"), "");

            var result = ProjectFingerprintScanner.Scan(dir.FullName, ignoreRules: ["vendor"]);

            Assert.False(result.Supported);
            Assert.Equal("NoRecognizedDotNetProjectFiles", result.Reason);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
