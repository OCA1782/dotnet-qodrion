using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

public class AnthropicAiProviderTests
{
    [Fact]
    public void Constructor_MissingApiKey_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new AnthropicAiProvider(apiKey: "", model: "test-model"));
        Assert.Contains("API key", ex.Message);
    }

    [Fact]
    public void Constructor_MissingModel_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new AnthropicAiProvider(apiKey: "test-key", model: ""));
        Assert.Contains("model", ex.Message);
    }

    [Fact]
    public void Constructor_ApiKeyAndModelPresent_DoesNotThrow()
    {
        var provider = new AnthropicAiProvider(apiKey: "test-key", model: "test-model");

        Assert.NotNull(provider);
    }
}
