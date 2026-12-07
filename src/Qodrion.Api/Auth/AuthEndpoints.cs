using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.PolicyLite;

namespace Qodrion.Api.Auth;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api");

        group.MapGet("/auth/status", async (QodrionDbContext db) =>
        {
            var setupRequired = !await db.Users.AnyAsync();
            return Results.Ok(new SetupStatusResponse(setupRequired));
        });

        group.MapPost("/setup/first-admin", async (FirstAdminSetupRequest request, QodrionDbContext db, IAuditLogger audit) =>
        {
            if (await db.Users.AnyAsync())
            {
                return Results.Conflict(new { message = "First admin setup already completed." });
            }

            var (result, error) = await CreateTenantAndAdminAsync(request, db, audit, source: "first-admin-setup");
            if (error is not null)
            {
                return error;
            }

            return Results.Created($"/api/users/{result!.Id}", result);
        });

        // QODR-0095 — `first-admin-setup` yalnızca sistemde hiç kullanıcı
        // yokken (global kontrol) çalışır; bu, ikinci bir tenant'ın
        // sonradan var olabilmesinin tek yolu değil. Bu endpoint,
        // gate'lenmemiş — her zaman izin verilen — yeni bir tenant +
        // admin oluşturur. Unauthenticated (first-admin-setup gibi):
        // yeni tenant'ın henüz hiçbir kullanıcısı olmadığı için
        // olağan bir şekilde kimlik doğrulanamaz.
        // QODR-0155 — bu uç nokta kimlik doğrulamasız kalmaya devam ediyor
        // (QODR-0095'teki bilinçli karar), ama artık IP başına saatte 3 ile
        // sınırlı (brute-force/otomatik kitlesel tenant oluşturmayı
        // engeller) ve her oluşturma ayrı bir `TenantCreated` audit olayına
        // sahip (önceden yalnızca `UserCreated` vardı — "kim, ne zaman, ne
        // sıklıkla yeni tenant açtı" sorusu bir tenant'ın KENDİ audit
        // log'undan dahi cevaplanamıyordu).
        group.MapPost("/tenants", async (FirstAdminSetupRequest request, QodrionDbContext db, IAuditLogger audit) =>
        {
            var (result, error) = await CreateTenantAndAdminAsync(request, db, audit, source: "tenant-signup");
            if (error is not null)
            {
                return error;
            }

            await audit.LogAsync(result!.TenantId, "TenantCreated", nameof(Tenant), result.TenantId.ToString(), actorId: null,
                metadata: new { result.Username });

            return Results.Created($"/api/users/{result.Id}", result);
        }).RequireRateLimiting("tenant-signup");

        group.MapPost("/auth/login", async (LoginRequest request, QodrionDbContext db, JwtTokenService tokenService) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Username == request.Username);
            if (user is null || user.Status != UserStatus.Active)
            {
                return Results.Unauthorized();
            }

            var hasher = new PasswordHasher<User>();
            var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
            if (result == PasswordVerificationResult.Failed)
            {
                return Results.Unauthorized();
            }

            var token = tokenService.CreateToken(user, request.RememberMe);
            return Results.Ok(new LoginResponse(token, user.Username, user.Role.ToString()));
        }).RequireRateLimiting("login").Produces<LoginResponse>();

        // QODR-0181 — oturum süresi dolmadan kullanıcı "oturumu uzat"ı seçtiğinde yeni token: GEÇERLİ token
        // şart (süresi dolmuş token yenilenemez), kullanıcı hâlâ var ve Active olmalı.
        group.MapPost("/auth/refresh", async (RefreshRequest request, ClaimsPrincipal principal, QodrionDbContext db,
            JwtTokenService tokenService) =>
        {
            var userId = principal.GetUserId();
            var user = userId is null ? null : await db.Users.FindAsync(userId);
            if (user is null || user.Status != UserStatus.Active)
            {
                return Results.Unauthorized();
            }

            var token = tokenService.CreateToken(user, request.RememberMe);
            return Results.Ok(new LoginResponse(token, user.Username, user.Role.ToString()));
        }).RequireAuthorization().Produces<LoginResponse>();

        group.MapPost("/auth/logout", () => Results.Ok(new { message = "Logged out." }))
            .RequireAuthorization();

        group.MapGet("/me", async (ClaimsPrincipal principal, QodrionDbContext db) =>
        {
            var userId = principal.GetUserId();
            var user = userId is null ? null : await db.Users.FindAsync(userId);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new MeResponse(
                user.Id, user.TenantId, user.DisplayName, user.Username,
                user.Role.ToString(), user.Status.ToString()));
        }).RequireAuthorization().Produces<MeResponse>();
    }

    /// <summary>
    /// QODR-0095 — hem `/setup/first-admin` hem `/tenants` tarafından
    /// paylaşılır: yeni bir `Tenant` + o tenant'ın ilk `Admin` kullanıcısını
    /// + built-in policy pack'i + varsayılan gate eşiklerini tek bir atomik
    /// `SaveChangesAsync` içinde oluşturur. `Username` global olarak unique
    /// olduğundan (tenant'a özgü değil), iki farklı tenant bile aynı
    /// kullanıcı adını paylaşamaz — bu, `first-admin-setup`'ın tek
    /// tenant'lık MVP'de hiç karşılaşmadığı ama `/tenants` için gerçek bir
    /// senaryo olan bir çakışma kontrolü gerektirir.
    /// </summary>
    private static async Task<(MeResponse? Result, IResult? Error)> CreateTenantAndAdminAsync(
        FirstAdminSetupRequest request, QodrionDbContext db, IAuditLogger audit, string source)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return (null, Results.BadRequest(new { message = "Username and password are required." }));
        }

        if (await db.Users.AnyAsync(u => u.Username == request.Username))
        {
            return (null, Results.Conflict(new { message = "Username already exists." }));
        }

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = request.TenantName };
        var hasher = new PasswordHasher<User>();

        var admin = new User
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            DisplayName = request.DisplayName,
            Username = request.Username,
            PasswordHash = string.Empty,
            Role = UserRole.Admin,
            Status = UserStatus.Active,
        };
        admin.PasswordHash = hasher.HashPassword(admin, request.Password);

        db.Tenants.Add(tenant);
        db.Users.Add(admin);
        PolicyPackSeeder.SeedBuiltInPack(db, tenant.Id);
        db.GateThresholdConfigs.Add(new GateThresholdConfig { Id = Guid.NewGuid(), TenantId = tenant.Id });
        await db.SaveChangesAsync();

        await audit.LogAsync(tenant.Id, "UserCreated", nameof(User), admin.Id.ToString(), actorId: null,
            metadata: new { admin.Username, Role = admin.Role.ToString(), Source = source });

        var result = new MeResponse(
            admin.Id, admin.TenantId, admin.DisplayName, admin.Username,
            admin.Role.ToString(), admin.Status.ToString());
        return (result, null);
    }
}
