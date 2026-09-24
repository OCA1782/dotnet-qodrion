using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class CiCdAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public async Task NoCiConfig_ProducesNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-cicd-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk"></Project>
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
    public async Task CiConfigMissingBothSteps_ProducesBothFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-cicd-");
        try
        {
            var workflowsDir = Directory.CreateDirectory(Path.Combine(dir.FullName, ".github", "workflows"));
            await File.WriteAllTextAsync(Path.Combine(workflowsDir.FullName, "build.yml"), """
                name: build
                on: [push]
                jobs:
                  build:
                    runs-on: ubuntu-latest
                    steps:
                      - run: dotnet build
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-CICD-001");
            Assert.Contains(findings, f => f.RuleId == "QD-CICD-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CiConfigWithSecretScan_DoesNotProduceCicd001()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-cicd-");
        try
        {
            var workflowsDir = Directory.CreateDirectory(Path.Combine(dir.FullName, ".github", "workflows"));
            await File.WriteAllTextAsync(Path.Combine(workflowsDir.FullName, "build.yml"), """
                name: build
                on: [push]
                jobs:
                  build:
                    runs-on: ubuntu-latest
                    steps:
                      - uses: gitleaks/gitleaks-action@v2
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-CICD-001");
            Assert.Contains(findings, f => f.RuleId == "QD-CICD-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CiConfigWithBothSteps_ProducesNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-cicd-");
        try
        {
            var workflowsDir = Directory.CreateDirectory(Path.Combine(dir.FullName, ".github", "workflows"));
            await File.WriteAllTextAsync(Path.Combine(workflowsDir.FullName, "build.yml"), """
                name: build
                on: [push]
                jobs:
                  build:
                    runs-on: ubuntu-latest
                    steps:
                      - uses: gitleaks/gitleaks-action@v2
                      - uses: snyk/actions/dotnet@master
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new CiCdAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
