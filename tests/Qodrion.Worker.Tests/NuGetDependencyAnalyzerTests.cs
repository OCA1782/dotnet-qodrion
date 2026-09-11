using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class NuGetDependencyAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, true, false, "dotnet-legacy");

    [Fact]
    public async Task PackagesConfig_ProducesLegacyDependencyFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nuget-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "packages.config"), """
                <?xml version="1.0" encoding="utf-8"?>
                <packages>
                  <package id="Newtonsoft.Json" version="13.0.3" targetFramework="net472" />
                </packages>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-LEGACY-DEP-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ModernPackageReference_DoesNotProduceLegacyDependencyFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nuget-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Modern.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-LEGACY-DEP-001");
            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task OutdatedPackageVersion_ProducesFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nuget-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Old.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="Newtonsoft.Json" Version="9.0.1" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-DEP-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task KnownVulnerablePackage_ProducesCriticalFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nuget-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Vulnerable.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <ItemGroup>
                    <PackageReference Include="Microsoft.OpenApi" Version="2.0.0" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            var finding = Assert.Single(findings);
            Assert.Equal("QD-DOTNET-DEP-002", finding.RuleId);
            Assert.Equal(Severity.Critical, finding.Severity);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new NuGetDependencyAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
