using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

public class StubAiProviderTests
{
    [Fact]
    public async Task CompleteAsync_IsDeterministic_ForSameInput()
    {
        var provider = new StubAiProvider();
        const string prompt = "RuleId: QD-DOTNET-SEC-001\nTitle: Hardcoded secret detected.";

        var first = await provider.CompleteAsync(prompt);
        var second = await provider.CompleteAsync(prompt);

        Assert.Equal(first.Text, second.Text);
        Assert.Equal(first.Model, second.Model);
        Assert.Equal(first.TokenCount, second.TokenCount);
    }

    [Fact]
    public async Task CompleteAsync_ReturnsStubModelName()
    {
        var provider = new StubAiProvider();

        var result = await provider.CompleteAsync("some prompt");

        Assert.Equal(StubAiProvider.ModelName, result.Model);
    }

    [Fact]
    public async Task CompleteAsync_ResponseReflectsPromptContent()
    {
        var provider = new StubAiProvider();
        const string prompt = "RuleId: QD-DOTNET-SEC-001\nTitle: Hardcoded secret detected.";

        var result = await provider.CompleteAsync(prompt);

        Assert.Contains("QD-DOTNET-SEC-001", result.Text);
    }

    [Fact]
    public async Task CompleteAsync_EstimatesTokenCountFromPromptLength()
    {
        var provider = new StubAiProvider();

        var shortResult = await provider.CompleteAsync("abcd");
        var longResult = await provider.CompleteAsync(new string('x', 400));

        Assert.True(longResult.TokenCount > shortResult.TokenCount);
        Assert.True(shortResult.TokenCount >= 1);
    }
}
