using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class DockerfileAnalyzerTests
{
    private static readonly ProjectTechStack WithDockerfile = new(false, false, false, false, true, "dotnet-modern");

    [Fact]
    public async Task MissingUser_ProducesRootUserFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-docker-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/aspnet:10.0\nHEALTHCHECK CMD curl -f http://localhost/health || exit 1\n");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOCKER-SEC-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task MissingHealthcheck_ProducesFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-docker-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/aspnet:10.0\nUSER app\n");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOCKER-SEC-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LatestTag_ProducesFinding()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-docker-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM node:latest\nUSER app\nHEALTHCHECK CMD echo ok\n");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOCKER-SEC-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WellFormedDockerfile_ProducesNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-docker-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"), """
                FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
                WORKDIR /src

                FROM mcr.microsoft.com/dotnet/aspnet:10.0
                USER app
                HEALTHCHECK CMD curl -f http://localhost/health || exit 1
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
        var analyzer = new DockerfileAnalyzer();
        var context = new AnalyzerContext(rootPath, WithDockerfile, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
