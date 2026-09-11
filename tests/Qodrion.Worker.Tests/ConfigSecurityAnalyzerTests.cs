using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class ConfigSecurityAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, true, false, false, "dotnet-legacy");

    [Fact]
    public async Task DetectsPlainTextConnectionStringPassword_InWebConfig()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-config-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "web.config"), """
                <configuration>
                  <connectionStrings>
                    <add name="Default" connectionString="Server=.;Database=Db;User Id=sa;Password=RealSecret123!" />
                  </connectionStrings>
                </configuration>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-CONFIG-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DetectsDebugTrueAndCustomErrorsOff_InWebConfig()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-config-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "web.config"), """
                <configuration>
                  <system.web>
                    <compilation debug="true" />
                    <customErrors mode="Off" />
                  </system.web>
                </configuration>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Equal(2, findings.Count(f => f.RuleId == "QD-DOTNET-CONFIG-002"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DetectsEmbeddedSecret_InAppsettingsJson()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-config-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "appsettings.json"),
                """{ "ExternalApi": { "ApiKey": "sk-real-value-1234567890" } }""");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-CONFIG-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DetectsConnectionStringPassword_InAppsettingsJson()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-config-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "appsettings.json"),
                """{ "ConnectionStrings": { "Postgres": "Host=db;Password=RealSecret123!" } }""");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-CONFIG-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CleanConfig_WithEnvVarPlaceholders_ProducesNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-config-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "appsettings.json"), """
                {
                  "ExternalApi": { "ApiKey": "${API_KEY}" },
                  "Jwt": { "Secret": "changeme" },
                  "ConnectionStrings": { "Postgres": "Host=db;Username=app" }
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "web.config"), """
                <configuration>
                  <system.web>
                    <compilation debug="false" />
                    <customErrors mode="On" />
                  </system.web>
                </configuration>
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
        var analyzer = new ConfigSecurityAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
