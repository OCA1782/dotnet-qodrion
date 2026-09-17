using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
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

            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.BadRequest(new { message = "Username and password are required." });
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
                metadata: new { admin.Username, Role = admin.Role.ToString(), Source = "first-admin-setup" });

            return Results.Created($"/api/users/{admin.Id}", new MeResponse(
                admin.Id, admin.TenantId, admin.DisplayName, admin.Username,
                admin.Role.ToString(), admin.Status.ToString()));
        });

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

            var token = tokenService.CreateToken(user);
            return Results.Ok(new LoginResponse(token, user.Username, user.Role.ToString()));
        });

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
        }).RequireAuthorization();
    }
}
