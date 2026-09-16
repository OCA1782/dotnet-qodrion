using Microsoft.Extensions.Options;
using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

public class AnthropicAiProviderTests
{
    [Fact]
    public void Constructor_MissingApiKey_ThrowsInvalidOperationException()
    {
        var options = Options.Create(new AiOptions
        {
            Provider = AiOptions.AnthropicProvider,
            AnthropicApiKey = null,
            AnthropicModel = "test-model",
        });

        var ex = Assert.Throws<InvalidOperationException>(() => new AnthropicAiProvider(options));
        Assert.Contains("AnthropicApiKey", ex.Message);
    }

    [Fact]
    public void Constructor_MissingModel_ThrowsInvalidOperationException()
    {
        var options = Options.Create(new AiOptions
        {
            Provider = AiOptions.AnthropicProvider,
            AnthropicApiKey = "test-key",
            AnthropicModel = null,
        });

        var ex = Assert.Throws<InvalidOperationException>(() => new AnthropicAiProvider(options));
        Assert.Contains("AnthropicModel", ex.Message);
    }

    [Fact]
    public void Constructor_ApiKeyAndModelPresent_DoesNotThrow()
    {
        var options = Options.Create(new AiOptions
        {
            Provider = AiOptions.AnthropicProvider,
            AnthropicApiKey = "test-key",
            AnthropicModel = "test-model",
        });

        var provider = new AnthropicAiProvider(options);

        Assert.NotNull(provider);
    }
}
