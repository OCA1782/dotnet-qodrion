namespace Qodrion.Api.Auth;

public record FirstAdminSetupRequest(string TenantName, string DisplayName, string Username, string Password);

public record LoginRequest(string Username, string Password, bool RememberMe = false);

public record LoginResponse(string Token, string Username, string Role);

public record SetupStatusResponse(bool SetupRequired);

public record MeResponse(Guid Id, Guid TenantId, string DisplayName, string Username, string Role, string Status);
