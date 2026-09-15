using Qodrion.Worker.Remediation;
using Xunit;

namespace Qodrion.Worker.Tests;

public class DryRunValidatorTests
{
    [Fact]
    public void Validate_ValidCSharpContent_ReturnsSuccess()
    {
        var result = DryRunValidator.Validate("Sample.cs", "public class Sample { }\n");

        Assert.True(result.Success);
        Assert.Null(result.Diagnostics);
    }

    [Fact]
    public void Validate_SyntacticallyBrokenCSharpContent_ReturnsFailureWithDiagnostics()
    {
        var result = DryRunValidator.Validate("Sample.cs", "public class Sample {\n");

        Assert.False(result.Success);
        Assert.NotNull(result.Diagnostics);
    }

    [Fact]
    public void Validate_NonCSharpNonEmptyContent_ReturnsSuccess()
    {
        var result = DryRunValidator.Validate("Dockerfile", "FROM mcr.microsoft.com/dotnet/aspnet:10.0\nUSER app\n");

        Assert.True(result.Success);
    }

    [Fact]
    public void Validate_NonCSharpEmptyContent_ReturnsFailure()
    {
        var result = DryRunValidator.Validate("Dockerfile", "   ");

        Assert.False(result.Success);
        Assert.NotNull(result.Diagnostics);
    }
}
