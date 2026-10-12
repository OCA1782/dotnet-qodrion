using Qodrion.Api.Data.Entities;
using Qodrion.Api.Git;
using Xunit;

namespace Qodrion.Api.Tests;

public class GitCloneUrlBuilderTests
{
    [Fact]
    public void BuildAuthenticatedUrl_GitHub_EmbedsTokenOnly()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.GitHub, "https://github.com/owner/repo.git", username: null, token: "ghp_abc123");

        Assert.Equal("https://ghp_abc123@github.com/owner/repo.git", url);
    }

    [Fact]
    public void BuildAuthenticatedUrl_Bitbucket_NoUsername_UsesXTokenAuthSentinel()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.Bitbucket, "https://bitbucket.org/owner/repo.git", username: null, token: "bb_token_123");

        Assert.Equal("https://x-token-auth:bb_token_123@bitbucket.org/owner/repo.git", url);
    }

    [Fact]
    public void BuildAuthenticatedUrl_Bitbucket_WithUsername_UsesAppPasswordFormat()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.Bitbucket, "https://bitbucket.org/owner/repo.git", username: "jdoe", token: "app_password_123");

        Assert.Equal("https://jdoe:app_password_123@bitbucket.org/owner/repo.git", url);
    }

    [Fact]
    public void BuildAuthenticatedUrl_AzureDevOps_NoUsername_UsesPatPlaceholder()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.AzureDevOps, "https://dev.azure.com/org/project/_git/repo", username: null, token: "pat_abc");

        Assert.Equal("https://pat:pat_abc@dev.azure.com/org/project/_git/repo", url);
    }

    [Fact]
    public void BuildAuthenticatedUrl_AzureDevOps_WithUsername_UsesGivenUsername()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.AzureDevOps, "https://dev.azure.com/org/project/_git/repo", username: "myuser", token: "pat_abc");

        Assert.Equal("https://myuser:pat_abc@dev.azure.com/org/project/_git/repo", url);
    }

    [Fact]
    public void BuildAuthenticatedUrl_EscapesSpecialCharactersInToken()
    {
        var url = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.GitHub, "https://github.com/owner/repo.git", username: null, token: "to/ken@123");

        Assert.DoesNotContain("to/ken@123", url);
        Assert.Contains(Uri.EscapeDataString("to/ken@123"), url);
    }

    [Theory]
    [InlineData("https://ghp_realSecretToken123@github.com/owner/repo.git", "https://***@github.com/owner/repo.git")]
    [InlineData("https://x-token-auth:bb_secret@bitbucket.org/owner/repo.git", "https://***@bitbucket.org/owner/repo.git")]
    [InlineData(
        "fatal: Authentication failed for 'https://ghp_realSecretToken123@github.com/owner/repo.git/'",
        "fatal: Authentication failed for 'https://***@github.com/owner/repo.git/'")]
    public void Redact_StripsEmbeddedCredentialsFromUrl(string input, string expected)
    {
        Assert.Equal(expected, GitCloneUrlBuilder.Redact(input));
    }

    [Fact]
    public void Redact_LeavesUrlsWithoutCredentialsUnchanged()
    {
        const string url = "https://github.com/owner/repo.git";

        Assert.Equal(url, GitCloneUrlBuilder.Redact(url));
    }

    [Fact]
    public void Redact_NeverLeaksTheRawTokenSubstring()
    {
        const string secretToken = "ghp_superSecretTokenValue";
        var authenticatedUrl = GitCloneUrlBuilder.BuildAuthenticatedUrl(
            GitProviderKind.GitHub, "https://github.com/owner/repo.git", username: null, token: secretToken);

        var redacted = GitCloneUrlBuilder.Redact($"Clone failed: {authenticatedUrl}");

        Assert.DoesNotContain(secretToken, redacted);
    }
}
