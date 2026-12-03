using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Users;

public record CreateUserRequest([property: StringLength(200)] string DisplayName, [property: StringLength(100)] string Username, [property: StringLength(200)] string Password, [property: StringLength(50)] string Role);

public record UpdateRoleRequest([property: StringLength(50)] string Role);

public record UpdateStatusRequest([property: StringLength(50)] string Status);

public record UserResponse(
    Guid Id,
    string DisplayName,
    string Username,
    string Role,
    string Status,
    DateTime CreatedAtUtc);
