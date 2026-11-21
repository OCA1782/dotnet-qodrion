namespace Qodrion.Api.Git;

/// <summary>QODR-0155 — `Host` zorunlu: credential, YALNIZCA bu host için kullanılabilir (bkz. `TenantGitCredential.Host`).</summary>
public record CreateGitCredentialRequest(string Name, string Provider, string Host, string? Username, string Token);

public record GitCredentialResponse(
    Guid Id, string Name, string Provider, string? Host, string? Username, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
