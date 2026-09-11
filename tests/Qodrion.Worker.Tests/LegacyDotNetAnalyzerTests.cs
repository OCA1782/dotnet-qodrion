using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class LegacyDotNetAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, true, false, false, "dotnet-legacy");

    [Fact]
    public async Task ClassicFramework40_ProducesCriticalEolFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Legacy.csproj"), """
                <Project ToolsVersion="12.0">
                  <PropertyGroup>
                    <TargetFrameworkVersion>v4.0</TargetFrameworkVersion>
                  </PropertyGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            var finding = Assert.Single(findings, f => f.RuleId == "QD-LEGACY-EOL-001");
            Assert.Equal(Severity.Critical, finding.Severity);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ClassicFramework48_SupportedButLegacy_NoEolFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Legacy.csproj"), """
                <Project ToolsVersion="12.0">
                  <PropertyGroup>
                    <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
                  </PropertyGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId is "QD-LEGACY-EOL-001" or "QD-LEGACY-EOL-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Net10_ModernLts_NoEolFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Modern.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Net8_NearEol_ProducesMediumFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Net8.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            var finding = Assert.Single(findings);
            Assert.Equal("QD-LEGACY-EOL-002", finding.RuleId);
            Assert.Equal(Severity.Medium, finding.Severity);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SvcFile_ProducesWcfPatternFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "MyService.svc"), "<%@ ServiceHost %>");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-LEGACY-PATTERN-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AspxFile_ProducesWebFormsPatternFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-legacy-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Default.aspx"), "<%@ Page %>");

            var findings = await RunScanAsync(dir.FullName);

            var finding = Assert.Single(findings);
            Assert.Equal("QD-LEGACY-PATTERN-002", finding.RuleId);
            Assert.Equal(Severity.High, finding.Severity);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new LegacyDotNetAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
