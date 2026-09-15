using Qodrion.Worker.Messaging;
using Qodrion.Worker.Remediation;
using Xunit;

namespace Qodrion.Worker.Tests;

public class RemediationProcessorTests
{
    [Fact]
    public void Process_AllFindingsSucceed_ReturnsDryRunSucceededWithCombinedDiff()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Settings.cs"),
                "class Settings\n{\n    var apiKey = \"AKIAABCDEFGHIJKLMNOP\";\n}\n");
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/aspnet:10.0\n");

            var patchRunId = Guid.NewGuid();
            var request = new RemediationDryRunRequested(patchRunId, dir.FullName, new List<RemediationFindingInfo>
            {
                new(Guid.NewGuid(), "QD-DOTNET-SEC-001", PatchTemplateRegistry.SecretPlaceholderTemplate, "Settings.cs", 3, 3),
                new(Guid.NewGuid(), "QD-DOCKER-SEC-001", PatchTemplateRegistry.DockerfileUserTemplate, "Dockerfile", null, null),
            });

            var result = RemediationProcessor.Process(dir.FullName, request);

            Assert.Equal(patchRunId, result.PatchRunId);
            Assert.Equal("DryRunSucceeded", result.Status);
            Assert.NotNull(result.DiffText);
            Assert.Contains("Settings.cs", result.DiffText);
            Assert.Contains("Dockerfile", result.DiffText);
            Assert.Null(result.ValidationDiagnostics);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Process_OneFindingFails_ReturnsDryRunFailedWithDiagnostics()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Settings.cs"),
                "class Settings\n{\n    var apiKey = \"AKIAABCDEFGHIJKLMNOP\";\n}\n");

            var patchRunId = Guid.NewGuid();
            var request = new RemediationDryRunRequested(patchRunId, dir.FullName, new List<RemediationFindingInfo>
            {
                new(Guid.NewGuid(), "QD-DOTNET-SEC-001", PatchTemplateRegistry.SecretPlaceholderTemplate, "Settings.cs", 3, 3),
                new(Guid.NewGuid(), "QD-DOCKER-SEC-001", PatchTemplateRegistry.DockerfileUserTemplate, "MissingDockerfile", null, null),
            });

            var result = RemediationProcessor.Process(dir.FullName, request);

            Assert.Equal("DryRunFailed", result.Status);
            Assert.NotNull(result.ValidationDiagnostics);
            Assert.Contains("MissingDockerfile", result.ValidationDiagnostics);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
