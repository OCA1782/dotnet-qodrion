namespace Qodrion.Api.WindowsAgent;

public record WindowsAgentStatusResponse(bool Connected, DateTime? LastHeartbeatAtUtc);
