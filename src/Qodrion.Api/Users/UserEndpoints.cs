using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Users;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/users").RequireAuthorization(Policies.AdminOnly);

        group.MapGet("", async (QodrionDbContext db) =>
        {
            var users = await db.Users
                .OrderBy(u => u.Username)
                .Select(u => new UserResponse(u.Id, u.DisplayName, u.Username, u.Role.ToString(), u.Status.ToString(), u.CreatedAtUtc))
                .ToListAsync();
            return Results.Ok(users);
        });

        group.MapPost("", async (CreateUserRequest request, QodrionDbContext db) =>
        {
            if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
            {
                return Results.BadRequest(new { message = $"Invalid role: {request.Role}" });
            }

            if (await db.Users.AnyAsync(u => u.Username == request.Username))
            {
                return Results.Conflict(new { message = "Username already exists." });
            }

            var tenant = await db.Tenants.FirstAsync();
            var hasher = new PasswordHasher<User>();

            var user = new User
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                DisplayName = request.DisplayName,
                Username = request.Username,
                PasswordHash = string.Empty,
                Role = role,
                Status = UserStatus.Active,
            };
            user.PasswordHash = hasher.HashPassword(user, request.Password);

            db.Users.Add(user);
            await db.SaveChangesAsync();
            // TODO(QODR-0010): AuditLog "UserCreated" event

            return Results.Created($"/api/users/{user.Id}", new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });

        group.MapPatch("/{id:guid}/role", async (Guid id, UpdateRoleRequest request, QodrionDbContext db) =>
        {
            if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
            {
                return Results.BadRequest(new { message = $"Invalid role: {request.Role}" });
            }

            var user = await db.Users.FindAsync(id);
            if (user is null)
            {
                return Results.NotFound();
            }

            user.Role = role;
            await db.SaveChangesAsync();
            // TODO(QODR-0010): AuditLog "UserRoleChanged" event

            return Results.Ok(new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });

        group.MapPatch("/{id:guid}/status", async (Guid id, UpdateStatusRequest request, QodrionDbContext db) =>
        {
            if (!Enum.TryParse<UserStatus>(request.Status, ignoreCase: true, out var status))
            {
                return Results.BadRequest(new { message = $"Invalid status: {request.Status}" });
            }

            var user = await db.Users.FindAsync(id);
            if (user is null)
            {
                return Results.NotFound();
            }

            user.Status = status;
            await db.SaveChangesAsync();
            // TODO(QODR-0010): AuditLog "UserStatusChanged" event

            return Results.Ok(new UserResponse(
                user.Id, user.DisplayName, user.Username, user.Role.ToString(), user.Status.ToString(), user.CreatedAtUtc));
        });
    }
}
