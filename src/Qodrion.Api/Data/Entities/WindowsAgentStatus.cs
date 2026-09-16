namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0069 — tek satırlık bir durum kaydı (tenant başına değil, tüm
/// dev/single-tenant kurulum için tek bir Windows Agent varsayılır —
/// v6.1 kapsamında çoklu-Agent senaryosu yok). Her heartbeat'te
/// upsert edilir; "Connected" durumu API'de `LastHeartbeatAtUtc`'ye
/// göre hesaplanır, burada saklanmaz.
/// </summary>
public class WindowsAgentStatus
{
    public Guid Id { get; set; }
    public DateTime LastHeartbeatAtUtc { get; set; }
}
