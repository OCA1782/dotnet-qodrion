using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

public class RedactionMiddlewareTests
{
    [Fact]
    public void Redact_AwsAccessKey_IsMasked()
    {
        var result = RedactionMiddleware.Redact("var key = \"AKIAABCDEFGHIJKLMNOP\";");

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", result.Text);
        Assert.Contains("[REDACTED]", result.Text);
    }

    [Fact]
    public void Redact_EmailAddress_IsMasked()
    {
        var result = RedactionMiddleware.Redact("Contact admin@example.com for access.");

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("admin@example.com", result.Text);
        Assert.Contains("[REDACTED]", result.Text);
    }

    [Fact]
    public void Redact_ConnectionStringPassword_IsMaskedButKeyNamePreserved()
    {
        var result = RedactionMiddleware.Redact("Server=.;Database=Db;User Id=sa;Password=RealSecret123!");

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("RealSecret123!", result.Text);
        Assert.Contains("Password=[REDACTED]", result.Text);
    }

    [Fact]
    public void Redact_JsonStyleSecret_IsMasked()
    {
        var result = RedactionMiddleware.Redact("""{ "ApiKey": "sk-1234567890abcdef" }""");

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("sk-1234567890abcdef", result.Text);
    }

    [Fact]
    public void Redact_PrivateKeyBlock_IsMasked()
    {
        var result = RedactionMiddleware.Redact(
            "-----BEGIN RSA PRIVATE KEY-----\nMIIExampleKeyData\n-----END RSA PRIVATE KEY-----");

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain("MIIExampleKeyData", result.Text);
    }

    [Fact]
    public void Redact_CleanText_ReturnsUnchangedAndFalse()
    {
        const string text = "This finding was detected in the Architecture category.";

        var result = RedactionMiddleware.Redact(text);

        Assert.False(result.RedactionApplied);
        Assert.Equal(text, result.Text);
        Assert.Equal(0, result.MatchCount);
    }

    [Fact]
    public void Redact_NullOrEmpty_DoesNotThrow()
    {
        var nullResult = RedactionMiddleware.Redact(null);
        var emptyResult = RedactionMiddleware.Redact(string.Empty);

        Assert.False(nullResult.RedactionApplied);
        Assert.False(emptyResult.RedactionApplied);
    }

    [Fact]
    public void Redact_MultipleSecretsInSameText_MasksAll()
    {
        var result = RedactionMiddleware.Redact(
            "AWS key AKIAABCDEFGHIJKLMNOP and email test@example.com and Password=Secret123!");

        Assert.True(result.MatchCount >= 3);
        Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", result.Text);
        Assert.DoesNotContain("test@example.com", result.Text);
        Assert.DoesNotContain("Secret123!", result.Text);
    }
}
