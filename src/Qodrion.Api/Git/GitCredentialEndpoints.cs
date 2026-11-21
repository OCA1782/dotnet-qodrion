using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Git;

/// <summary>
/// QODR-0151 — bir tenant'ın uzak Git repo taraması için sakladığı
/// kimlik bilgilerinin (PAT/token) CRUD'u. `AiSettingsEndpoints`'in
/// GET/PUT/DELETE deseniyle aynı (Admin-only, secret asla geri
/// dönmez, her değişiklik audit log'a yazılır) — tek fark, burada
/// tenant başına TEK bir satır değil, bir LİSTE yönetiliyor (PUT yok,
/// rotasyon = sil + yeniden oluştur).
/// </summary>
public static class GitCredentialEndpoints
{
    public static void MapGitCredentialEndpoints(this WebApplication app)
    {
        app.MapGet("/api/settings/git-credentials", async (
            QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var credentials = await db.TenantGitCredentials
                .Where(c => c.TenantId == tenantId)
                .OrderBy(c => c.Name)
                .ToListAsync(cancellationToken);

            return Results.Ok(credentials.Select(ToResponse).ToList());
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapPost("/api/settings/git-credentials", async (
            CreateGitCredentialRequest request,
            QodrionDbContext db,
            IDataProtectionProvider dataProtectionProvider,
            IAuditLogger audit,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Token))
            {
                return Results.BadRequest(new { message = "name and token are required." });
            }

            if (!Enum.TryParse<GitProviderKind>(request.Provider, ignoreCase: true, out var provider))
            {
                return Results.BadRequest(new { message = $"Invalid provider: {request.Provider}" });
            }

            // QODR-0155 — credential, kaydedildiği host DIŞINDA hiçbir yere
            // kullanılamaz (bkz. `TenantGitCredential.Host` yorumu); bu
            // yüzden `Host` zorunlu ve sade bir hostname olmalı (şema/path/
            // kimlik bilgisi İÇERMEMELİ — bunlar `GitUrl` alanına aittir).
            var host = request.Host?.Trim().ToLowerInvariant();
            // Self-hosted (Generic provider) sunucular bazen IP ile çalışır,
            // bu yüzden DNS hostname'in yanında IPv4/IPv6 de kabul edilir.
            var hostNameType = string.IsNullOrWhiteSpace(host) ? UriHostNameType.Unknown : Uri.CheckHostName(host);
            if (hostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            {
                return Results.BadRequest(new { message = "Host, şema/yol/boşluk içermeyen geçerli bir hostname olmalıdır (ör. 'github.com')." });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await db.TenantGitCredentials.AnyAsync(c => c.TenantId == tenantId && c.Name == request.Name, cancellationToken))
            {
                return Results.BadRequest(new { message = $"'{request.Name}' adında bir credential zaten var." });
            }

            var protector = dataProtectionProvider.CreateProtector(GitCredentialResolver.DataProtectionPurpose);
            var credential = new TenantGitCredential
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = request.Name,
                Provider = provider,
                Host = host,
                Username = string.IsNullOrWhiteSpace(request.Username) ? null : request.Username,
                EncryptedToken = protector.Protect(request.Token),
            };
            db.TenantGitCredentials.Add(credential);
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "TenantGitCredentialCreated", nameof(TenantGitCredential), credential.Id.ToString(),
                principal.GetUserId(), metadata: new { credential.Name, Provider = provider.ToString(), Host = host });

            return Results.Created($"/api/settings/git-credentials/{credential.Id}", ToResponse(credential));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapDelete("/api/settings/git-credentials/{id:guid}", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var credential = await db.TenantGitCredentials
                .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, cancellationToken);
            if (credential is null)
            {
                return Results.NotFound();
            }

            db.TenantGitCredentials.Remove(credential);
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "TenantGitCredentialRemoved", nameof(TenantGitCredential), credential.Id.ToString(), principal.GetUserId());

            return Results.NoContent();
        }).RequireAuthorization(Policies.AdminOnly);
    }

    private static GitCredentialResponse ToResponse(TenantGitCredential c) =>
        new(c.Id, c.Name, c.Provider.ToString(), c.Host, c.Username, c.CreatedAtUtc, c.UpdatedAtUtc);
}
