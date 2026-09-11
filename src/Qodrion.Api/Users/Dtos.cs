namespace Qodrion.Api.Users;

public record CreateUserRequest(string DisplayName, string Username, string Password, string Role);

public record UpdateRoleRequest(string Role);

public record UpdateStatusRequest(string Status);

public record UserResponse(
    Guid Id,
    string DisplayName,
    string Username,
    string Role,
    string Status,
    DateTime CreatedAtUtc);
