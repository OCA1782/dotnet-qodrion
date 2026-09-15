using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Orchestration;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0055 — v6.1 bölüm 17 "Zero False-Positive Baseline": temiz,
/// modern pratiklere uygun bir .NET Web API fixture'ında Critical/High
/// seviyesinde hiçbir yanlış alarm üretilmediğini doğrular. Medium/Low
/// bulgular (ör. `TestDiscoveryAnalyzer`'ın test projesi eksikliği
/// uyarısı) kabul edilir — kabul kriteri yalnızca Critical/High'a
/// odaklanır (bkz. görev dosyası).
/// </summary>
public class ZeroFalsePositiveBaselineTests
{
    [Fact]
    public async Task CleanBaselineRepo_ProducesNoCriticalOrHighFindings()
    {
        var root = await BuildCleanRepoAsync();
        try
        {
            var result = await ScanOrchestrator.RunAsync(root, ignoreRules: null);

            Assert.True(result.Supported, result.Reason);
            Assert.False(result.HasPartialFailure, string.Join(", ", result.FailedAnalyzers));

            var criticalHigh = result.Findings
                .Where(f => f.Severity is Severity.Critical or Severity.High)
                .ToList();

            Assert.True(criticalHigh.Count == 0,
                $"Expected 0 Critical/High findings on the clean baseline, got {criticalHigh.Count}: " +
                string.Join(", ", criticalHigh.Select(f => $"{f.RuleId} ({f.FilePath})")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<string> BuildCleanRepoAsync()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-zero-fp-baseline-").FullName;

        await WriteAsync(root, "Clean.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);

        // RoslynArchitectureAnalyzerTests.CleanController_DelegatingToService_ProducesNoArchFindings ile aynı desen.
        await WriteAsync(root, "CustomerController.cs", """
            namespace CleanBaseline.Api.Controllers;

            public class CustomerController
            {
                private readonly ICustomerService _customerService;

                public CustomerController(ICustomerService customerService)
                {
                    _customerService = customerService;
                }

                public object Get(int id) => _customerService.GetById(id);
            }
            """);

        // ConfigSecurityAnalyzerTests.CleanConfig_WithEnvVarPlaceholders_ProducesNoFindings ile aynı desen.
        await WriteAsync(root, "appsettings.json", """
            {
              "ExternalApi": { "ApiKey": "${API_KEY}" },
              "Jwt": { "Secret": "changeme" },
              "ConnectionStrings": { "Postgres": "Host=db;Username=app" }
            }
            """);
        await WriteAsync(root, "web.config", """
            <configuration>
              <system.web>
                <compilation debug="false" />
                <customErrors mode="On" />
              </system.web>
            </configuration>
            """);

        // DockerfileAnalyzerTests.WellFormedDockerfile_ProducesNoFindings ile aynı desen.
        await WriteAsync(root, "Dockerfile", """
            FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
            WORKDIR /src

            FROM mcr.microsoft.com/dotnet/aspnet:10.0
            USER app
            HEALTHCHECK CMD curl -f http://localhost/health || exit 1
            """);

        return root;
    }

    private static async Task WriteAsync(string root, string relativePath, string content)
    {
        var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, content);
    }
}
