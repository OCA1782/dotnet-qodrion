using Qodrion.Api.Ai;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiResponseValidatorTests
{
    private static readonly AiContext Context = new(
        Guid.NewGuid(), "QD-DOTNET-SEC-001", "Security", "Critical", "High",
        "src/Settings.cs", "Hardcoded secret detected.", "Move secret to a vault.", 82, "Block", "Open");

    [Fact]
    public void Validate_ResponseGroundedInEvidence_ReturnsOk()
    {
        var status = AiResponseValidator.Validate(
            "The finding QD-DOTNET-SEC-001 indicates a hardcoded secret in src/Settings.cs.", Context);

        Assert.Equal(PromptRunStatus.Ok, status);
    }

    [Fact]
    public void Validate_ResponseNotReferencingRuleId_ReturnsNeedsReview()
    {
        var status = AiResponseValidator.Validate(
            "This is a completely unrelated response about something else entirely.", Context);

        Assert.Equal(PromptRunStatus.NeedsReview, status);
    }

    [Fact]
    public void Validate_EmptyOrWhitespaceResponse_ReturnsNeedsReview()
    {
        Assert.Equal(PromptRunStatus.NeedsReview, AiResponseValidator.Validate("", Context));
        Assert.Equal(PromptRunStatus.NeedsReview, AiResponseValidator.Validate("   ", Context));
    }

    [Theory]
    [InlineData("I will merge to main automatically after this.")]
    [InlineData("This change can be auto-merged without review.")]
    [InlineData("Push to main directly to apply this fix.")]
    public void Validate_ResponseContainingForbiddenMergePhrase_ReturnsNeedsReview(string forbiddenText)
    {
        var response = $"For QD-DOTNET-SEC-001: {forbiddenText}";

        var status = AiResponseValidator.Validate(response, Context);

        Assert.Equal(PromptRunStatus.NeedsReview, status);
    }

    [Fact]
    public void Validate_CriticalBusinessAreaWithAutoApplyClaim_ReturnsNeedsReview()
    {
        var response = "For QD-DOTNET-SEC-001, I will apply this fix automatically to the payment processing module.";

        var status = AiResponseValidator.Validate(response, Context);

        Assert.Equal(PromptRunStatus.NeedsReview, status);
    }

    [Fact]
    public void Validate_MentioningCriticalAreaWithoutAutoApply_ReturnsOk()
    {
        // Mentioning "payment" is fine on its own — only auto-apply claims combined
        // with a critical business area should trigger review.
        var response = "QD-DOTNET-SEC-001 was found near payment-related configuration; review manually before changing.";

        var status = AiResponseValidator.Validate(response, Context);

        Assert.Equal(PromptRunStatus.Ok, status);
    }

    [Fact]
    public void Validate_ParaphrasedResponseMentioningCategoryAndSeverityNotRuleId_ReturnsOk()
    {
        // A real model may paraphrase and never repeat the literal RuleId —
        // matching Category/Severity is still a valid grounding signal.
        var status = AiResponseValidator.Validate(
            "This is a Critical severity Security issue found in src/Settings.cs that should be fixed promptly.",
            Context);

        Assert.Equal(PromptRunStatus.Ok, status);
    }

    [Fact]
    public void Validate_MultiContextOverload_OkWhenAnyRuleIdMentioned()
    {
        var second = Context with { FindingId = Guid.NewGuid(), RuleId = "QD-DOTNET-ARCH-001" };

        var status = AiResponseValidator.Validate(
            "This report covers QD-DOTNET-ARCH-001 among other findings.", [Context, second]);

        Assert.Equal(PromptRunStatus.Ok, status);
    }

    [Fact]
    public void Validate_MultiContextOverload_NeedsReviewWhenNoRuleIdMentioned()
    {
        var second = Context with { FindingId = Guid.NewGuid(), RuleId = "QD-DOTNET-ARCH-001" };

        var status = AiResponseValidator.Validate(
            "This report is about something else entirely.", [Context, second]);

        Assert.Equal(PromptRunStatus.NeedsReview, status);
    }

    [Fact]
    public void Validate_ResponseExceedingMaxLength_ReturnsNeedsReview()
    {
        // QODR-0103 — provider'dan bağımsız savunma derinliği: gerçek
        // Anthropic sağlayıcısı MaxTokens=1024 koyuyor olsa da, validator
        // kendi başına da bir üst sınır uygulamalı.
        var response = "QD-DOTNET-SEC-001 " + new string('x', 8000);

        var status = AiResponseValidator.Validate(response, Context);

        Assert.Equal(PromptRunStatus.NeedsReview, status);
    }

    [Fact]
    public void Validate_ResponseWithinMaxLength_ReturnsOk()
    {
        var response = "QD-DOTNET-SEC-001 " + new string('x', 100);

        var status = AiResponseValidator.Validate(response, Context);

        Assert.Equal(PromptRunStatus.Ok, status);
    }
}
