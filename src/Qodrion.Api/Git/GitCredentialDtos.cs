namespace Qodrion.Api.Git;

public record CreateGitCredentialRequest(string Name, string Provider, string? Username, string Token);

public record GitCredentialResponse(
    Guid Id, string Name, string Provider, string? Username, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
