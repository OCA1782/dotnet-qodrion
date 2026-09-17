using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Orchestration;
using Xunit;

namespace Qodrion.Worker.Tests;

public class ScanOrchestratorTests
{
    [Fact]
    public async Task RunAsync_UnsupportedProject_ReturnsNotSupportedWithNoFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            var result = await ScanOrchestrator.RunAsync(dir.FullName, ignoreRules: null);

            Assert.False(result.Supported);
            Assert.Equal("NoRecognizedDotNetProjectFiles", result.Reason);
            Assert.Empty(result.Findings);
            Assert.False(result.HasPartialFailure);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_SupportedProject_RunsMultipleAnalyzersAndCollectsFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Settings.cs"),
                "var key = \"AKIAABCDEFGHIJKLMNOP\";");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/aspnet:8.0\n");

            var result = await ScanOrchestrator.RunAsync(dir.FullName, ignoreRules: null);

            Assert.True(result.Supported);
            Assert.False(result.HasPartialFailure);
            Assert.NotNull(result.TechStack);
            Assert.True(result.TechStack!.HasCsProj);
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-001");
            Assert.Contains(result.Findings, f => f.AnalyzerName == "DockerfileAnalyzer");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_ProjectWithAllFourSecurityGapPatterns_ProducesAllFourNewRuleIds()
    {
        // QODR-0085 — QD-DOTNET-SEC-002..005'in tam ScanOrchestrator akışı
        // içinde (yalnızca izole analyzer değil) birlikte üretildiğini
        // ampirik olarak doğrular; QODR-0059'un "fiilen üretilen benzersiz
        // RuleId sayısı 22" tespitinin artık 26'ya çıktığının kanıtı.
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderController.cs"), """
                namespace Sample.Api.Controllers;

                public class OrderController : ControllerBase
                {
                    [HttpGet]
                    public object Get(int id) => null;
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Program.cs"), """
                var builder = WebApplication.CreateBuilder(args);
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("Dangerous", policy =>
                    {
                        policy.AllowAnyOrigin().AllowCredentials();
                    });
                });
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Hasher.cs"), """
                namespace Sample;

                public class Hasher
                {
                    public byte[] Hash(byte[] input)
                    {
                        using var md5 = MD5.Create();
                        return md5.ComputeHash(input);
                    }
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderRepository.cs"), """
                namespace Sample;

                public class OrderRepository
                {
                    public void Find(string id)
                    {
                        var command = new SqlCommand("SELECT * FROM Orders WHERE Id = " + id);
                    }
                }
                """);

            var result = await ScanOrchestrator.RunAsync(dir.FullName, ignoreRules: null);

            Assert.True(result.Supported);
            Assert.False(result.HasPartialFailure);
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-002");
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-003");
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-004");
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_WhenOneAnalyzerThrows_OtherFindingsSurviveAndFailureIsReported()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Settings.cs"),
                "var key = \"AKIAABCDEFGHIJKLMNOP\";");

            IReadOnlyList<IAnalyzer> analyzers = [new GitleaksSecretScanner(), new ThrowingAnalyzer()];

            var result = await ScanOrchestrator.RunAsync(dir.FullName, ignoreRules: null, analyzers: analyzers);

            Assert.True(result.Supported);
            Assert.True(result.HasPartialFailure);
            Assert.Contains("ThrowingAnalyzer", result.FailedAnalyzers);
            Assert.Contains(result.Findings, f => f.RuleId == "QD-DOTNET-SEC-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class ThrowingAnalyzer : IAnalyzer
    {
        public string Name => "ThrowingAnalyzer";
        public string Version => "1.0.0";

        public bool CanAnalyze(ProjectTechStack techStack) => true;

        public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
            => throw new InvalidOperationException("boom");
    }
}
