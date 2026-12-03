using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Users;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/users").RequireAuthorization(Policies.AdminOnly);

        group.MapGet("", async (QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            // QODR-0094 — daha önce hiçbir tenant filtresi yoktu: herhangi
            // bir Admin tüm tenant'ların kullanıcı listesini görebiliyordu.
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var users = await db.Users
                .Where(u => u.TenantId == tenantId)
                .OrderBy(u => u.Username)
                .Select(u => new UserResponse(u.Id, u.DisplayName, u.Username, u.Role.ToString(), u.Status.ToString(), u.CreatedAtUtc))
                .ToListAsync();
            return Results.Ok(users);
        });

        group.MapPost("", async (CreateUserRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
            {
                return Results.BadRequest(new { message = $"Invalid role: {request.Role}" });
            }

            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username == request.Username))
            {
                return Results.Conflict(new { message = "Username already exists." });
            }

            var hasher = new PasswordHasher<User>();

            var user = new User
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                DisplayName = request.DisplayName,
                Username = request.Username,
                PasswordHash = string.Empty,
                Role = role,
                Status = UserStatus.Active,
            };
            user.PasswordHash = hasher.HashPassword(user, request.Password);

            db.Users.Add(user);
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "UserCreated", nameof(User), user.Id.ToString(),
                principal.GetUserId(), metadata: new { user.Username, Role = user.Role.ToString() });

            return Results.Created($"/api/users/{user.Id}", new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });

        group.MapPatch("/{id:guid}/role", async (Guid id, UpdateRoleRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            // QODR-0094 — daha önce tenant kontrolü yoktu: herhangi bir
            // Admin, başka bir tenant'taki bir kullanıcının rolünü
            // değiştirebiliyordu. Var olmayan bir ID ile aynı `404`'ü
            // döndürüyoruz — başka bir tenant'taki bir ID'nin var olup
            // olmadığını sızdırmamak için.
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
            {
                return Results.BadRequest(new { message = $"Invalid role: {request.Role}" });
            }

            var user = await db.Users.FindAsync(id);
            if (user is null || user.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var previousRole = user.Role.ToString();
            user.Role = role;
            await db.SaveChangesAsync();

            await audit.LogAsync(user.TenantId, "UserRoleChanged", nameof(User), user.Id.ToString(),
                principal.GetUserId(), metadata: new { From = previousRole, To = user.Role.ToString() });

            return Results.Ok(new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });

        group.MapPatch("/{id:guid}/status", async (Guid id, UpdateStatusRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (!Enum.TryParse<UserStatus>(request.Status, ignoreCase: true, out var status))
            {
                return Results.BadRequest(new { message = $"Invalid status: {request.Status}" });
            }

            var user = await db.Users.FindAsync(id);
            if (user is null || user.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var previousStatus = user.Status.ToString();
            user.Status = status;
            await db.SaveChangesAsync();

            await audit.LogAsync(user.TenantId, "UserStatusChanged", nameof(User), user.Id.ToString(),
                principal.GetUserId(), metadata: new { From = previousStatus, To = user.Status.ToString() });

            return Results.Ok(new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });
    }
}
