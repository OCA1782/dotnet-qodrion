using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Auth;

public record FirstAdminSetupRequest([property: StringLength(200)] string TenantName, [property: StringLength(200)] string DisplayName, [property: StringLength(100)] string Username, [property: StringLength(200)] string Password);

public record LoginRequest([property: StringLength(100)] string Username, [property: StringLength(200)] string Password, bool RememberMe = false);

public record RefreshRequest(bool RememberMe = false);

public record LoginResponse(string Token, string Username, string Role);

public record SetupStatusResponse(bool SetupRequired);

public record MeResponse(Guid Id, Guid TenantId, string DisplayName, string Username, string Role, string Status);
