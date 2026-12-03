using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Git;

/// <summary>QODR-0155 — `Host` zorunlu: credential, YALNIZCA bu host için kullanılabilir (bkz. `TenantGitCredential.Host`).</summary>
public record CreateGitCredentialRequest([property: StringLength(200)] string Name, [property: StringLength(100)] string Provider, [property: StringLength(255)] string Host, [property: StringLength(100)] string? Username, [property: StringLength(4000)] string Token);

public record GitCredentialResponse(
    Guid Id, string Name, string Provider, string? Host, string? Username, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
