using Qodrion.Worker.Messaging;
using Qodrion.Worker.Remediation;
using Xunit;

namespace Qodrion.Worker.Tests;

public class PatchTemplateRegistryTests
{
    [Fact]
    public void Apply_SecretPlaceholder_ReplacesStringLiteralWithEnvironmentVariableLookup()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Settings.cs"),
                "class Settings\n{\n    var apiKey = \"AKIAABCDEFGHIJKLMNOP\";\n}\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOTNET-SEC-001", PatchTemplateRegistry.SecretPlaceholderTemplate,
                "Settings.cs", LineStart: 3, LineEnd: 3);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.True(result.Success);
            Assert.Contains("Environment.GetEnvironmentVariable(\"API_KEY\")", result.ModifiedContent);
            Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", result.ModifiedContent);
            Assert.Contains("--- a/Settings.cs", result.DiffText);
            Assert.Contains("+++ b/Settings.cs", result.DiffText);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_SecretPlaceholder_WhenLineHasNoStringLiteral_ReturnsFailure()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Settings.cs"), "var x = 1;\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOTNET-SEC-001", PatchTemplateRegistry.SecretPlaceholderTemplate,
                "Settings.cs", LineStart: 1, LineEnd: 1);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.False(result.Success);
            Assert.NotNull(result.ErrorMessage);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_DockerfileUser_InsertsUserLineAfterLastFromInstruction()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build\nWORKDIR /src\nFROM mcr.microsoft.com/dotnet/aspnet:10.0\nENTRYPOINT [\"dotnet\", \"App.dll\"]\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOCKER-SEC-001", PatchTemplateRegistry.DockerfileUserTemplate,
                "Dockerfile", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.True(result.Success);
            var lines = result.ModifiedContent!.Split('\n');
            var lastFromIndex = Array.FindLastIndex(lines, l => l.StartsWith("FROM"));
            Assert.Equal("USER app", lines[lastFromIndex + 1]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_DockerfileUser_WhenNoFromInstruction_ReturnsFailure()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"), "RUN echo hi\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOCKER-SEC-001", PatchTemplateRegistry.DockerfileUserTemplate,
                "Dockerfile", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.False(result.Success);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_DockerfileHealthcheck_InsertsHealthcheckLineAfterLastFromInstruction()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build\nWORKDIR /src\nFROM mcr.microsoft.com/dotnet/aspnet:10.0\nENTRYPOINT [\"dotnet\", \"App.dll\"]\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOCKER-SEC-002", PatchTemplateRegistry.DockerfileHealthcheckTemplate,
                "Dockerfile", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.True(result.Success);
            var lines = result.ModifiedContent!.Split('\n');
            var lastFromIndex = Array.FindLastIndex(lines, l => l.StartsWith("FROM"));
            Assert.StartsWith("HEALTHCHECK", lines[lastFromIndex + 1]);
            Assert.Contains("--- a/Dockerfile", result.DiffText);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_DockerfileHealthcheck_WhenNoFromInstruction_ReturnsFailure()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"), "RUN echo hi\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOCKER-SEC-002", PatchTemplateRegistry.DockerfileHealthcheckTemplate,
                "Dockerfile", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.False(result.Success);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_TestSkeleton_GeneratesAdjacentTestFileWithMinimalXunitSkeleton()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "Services"));
            File.WriteAllText(Path.Combine(dir.FullName, "Services", "OrderService.cs"),
                "namespace Sample.Services;\n\npublic class OrderService\n{\n}\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOTNET-TEST-002", PatchTemplateRegistry.TestSkeletonTemplate,
                "Services/OrderService.cs", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.True(result.Success);
            Assert.Equal("Services/OrderServiceTests.cs", result.ModifiedFilePath);
            Assert.Contains("class OrderServiceTests", result.ModifiedContent);
            Assert.Contains("[Fact]", result.ModifiedContent);
            Assert.Contains("--- /dev/null", result.DiffText);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Apply_TestSkeleton_WhenNoClassDeclaration_ReturnsFailure()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-remediation-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Empty.cs"), "// nothing here\n");

            var finding = new RemediationFindingInfo(
                Guid.NewGuid(), "QD-DOTNET-TEST-002", PatchTemplateRegistry.TestSkeletonTemplate,
                "Empty.cs", LineStart: null, LineEnd: null);

            var result = PatchTemplateRegistry.Apply(dir.FullName, finding);

            Assert.False(result.Success);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
