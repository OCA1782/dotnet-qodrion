using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

public class PromptTemplateRegistryTests
{
    private static readonly AiContext Context = new(
        Guid.NewGuid(), "QD-DOTNET-SEC-001", "Security", "Critical", "High",
        "src/Settings.cs", "Hardcoded secret detected.", "Move secret to a vault.", 82, "Block", "Open");

    [Fact]
    public void BuildExplainFindingPrompt_ContainsTemplateIdVersionAndContextFields()
    {
        var result = PromptTemplateRegistry.BuildExplainFindingPrompt(Context);

        Assert.Equal(PromptTemplateRegistry.ExplainFindingTemplateId, result.TemplateId);
        Assert.Equal("3", result.TemplateVersion);
        Assert.Contains("QD-DOTNET-SEC-001", result.PromptText);
        Assert.Contains("Hardcoded secret detected.", result.PromptText);
    }

    [Fact]
    public void BuildSuggestRemediationPrompt_ContainsGuardrailsAndContextFields()
    {
        var result = PromptTemplateRegistry.BuildSuggestRemediationPrompt(Context);

        Assert.Equal(PromptTemplateRegistry.SuggestRemediationTemplateId, result.TemplateId);
        Assert.Contains("QD-DOTNET-SEC-001", result.PromptText);
        Assert.Contains("Move secret to a vault.", result.PromptText);
        Assert.Contains("main branch", result.PromptText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildGenerateReportNarrativePrompt_ListsAllFindings()
    {
        var second = Context with { FindingId = Guid.NewGuid(), RuleId = "QD-DOTNET-ARCH-001", RedactedTitle = "Business logic in controller." };

        var result = PromptTemplateRegistry.BuildGenerateReportNarrativePrompt([Context, second]);

        Assert.Equal(PromptTemplateRegistry.GenerateReportNarrativeTemplateId, result.TemplateId);
        Assert.Contains("QD-DOTNET-SEC-001", result.PromptText);
        Assert.Contains("QD-DOTNET-ARCH-001", result.PromptText);
    }
}
