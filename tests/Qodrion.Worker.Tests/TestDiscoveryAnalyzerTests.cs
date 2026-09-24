using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class TestDiscoveryAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public async Task NoTestProject_ProducesTest001()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk"></Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-TEST-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TestProjectWithoutCoverage_ProducesTest005()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.Tests.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="xunit" Version="2.9.0" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-TEST-001");
            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-TEST-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ServiceWithoutTest_ProducesTest002()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderService.cs"), """
                namespace Sample;

                public class OrderService
                {
                    public void Place() { }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-TEST-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WellTestedProject_ProducesNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderService.cs"), """
                namespace Sample;

                public class OrderService
                {
                    public void Place() { }
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderServiceTests.cs"), """
                namespace Sample.Tests;

                public class OrderServiceTests
                {
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.Tests.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="xunit" Version="2.9.0" />
                    <PackageReference Include="coverlet.collector" Version="6.0.0" />
                  </ItemGroup>
                </Project>
                """);
            // QODR-0121 — TEST-003 (integration test eksikliği) tetiklenmesin
            // diye ayrı bir integration test projesi de eklenir.
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.IntegrationTests.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="xunit" Version="2.9.0" />
                  </ItemGroup>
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
    public async Task TestProjectsExist_ButNoneAreIntegrationTests_ProducesTest003()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.Tests.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="xunit" Version="2.9.0" />
                    <PackageReference Include="coverlet.collector" Version="6.0.0" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-TEST-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CiConfigExists_ButDoesNotRunTests_ProducesTest004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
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

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-TEST-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CiConfigRunsTests_DoesNotProduceTest004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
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
                      - run: dotnet test
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-TEST-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task NoCiConfig_DoesNotProduceTest004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-testdisc-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk"></Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-TEST-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new TestDiscoveryAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
