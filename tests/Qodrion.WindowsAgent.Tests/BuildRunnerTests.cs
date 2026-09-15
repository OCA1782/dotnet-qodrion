using System.Text.Json;
using Qodrion.WindowsAgent;
using Qodrion.WindowsAgent.Messaging;

namespace Qodrion.WindowsAgent.Tests;

/// <summary>
/// QODR-0057 — gerçek `dotnet build` çağrısıyla smoke-test doğrulaması
/// (fixture .csproj'lar gerçekten derlenir/derlenemez). Windows Agent'ın
/// kendisi "minimal ama gerçek bileşen" kullanıcı kararına göre burada
/// gerçek bir build çalıştırır — mock/stub yoktur.
/// </summary>
public class BuildRunnerTests
{
    [Fact]
    public async Task RunAsync_ValidProject_ReturnsSucceededWithZeroErrors()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-agent-build-ok-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Program.cs"), """
                namespace Sample;

                public class Calculator
                {
                    public int Add(int a, int b) => a + b;
                }
                """);

            var result = await BuildRunner.RunAsync(Path.Combine(dir.FullName, "Sample.csproj"));

            Assert.Equal("Succeeded", result.Status);
            Assert.Equal(0, result.ErrorCount);
            Assert.Null(result.DiagnosticsSummary);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_ProjectWithSyntaxError_ReturnsFailedWithErrorCountAndDiagnostics()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-agent-build-fail-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Broken.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
            // Kasıtlı syntax hatası: eksik noktalı virgül + kapanmamış blok.
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Broken.cs"), """
                namespace Broken;

                public class Widget
                {
                    public int Value { get set }

                    public int Compute()
                    {
                        int x = 5
                        return x;
                    }
                }
                """);

            var result = await BuildRunner.RunAsync(Path.Combine(dir.FullName, "Broken.csproj"));

            Assert.Equal("Failed", result.Status);
            Assert.True(result.ErrorCount > 0, "Expected at least one compiler error to be reported.");
            Assert.NotNull(result.DiagnosticsSummary);

            // Güvenlik kriteri: tanılama özeti yalnızca derleyici metadata'sı
            // içerir (dosya:satır + hata kodu + mesaj) — kaynak kodun kendisi
            // (ör. "public int Compute()" satırı) payload'a asla yazılmaz.
            Assert.DoesNotContain("public int Compute", result.DiagnosticsSummary);
            Assert.DoesNotContain("get set", result.DiagnosticsSummary);

            // Kabul kriteri 3: gerçek RabbitMQ mesaj payload'ının (serialize
            // edilmiş `WindowsAgentBuildCompleted`) kaynak kod içermediği,
            // yalnızca path + yapılandırılmış sonuç taşıdığı doğrulanır.
            var message = new WindowsAgentBuildCompleted(Guid.NewGuid(), result.Status, result.ErrorCount, result.DiagnosticsSummary);
            var serialized = JsonSerializer.Serialize(message);
            Assert.DoesNotContain("public int Compute", serialized);
            Assert.DoesNotContain("get set", serialized);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
