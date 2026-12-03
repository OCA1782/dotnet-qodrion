using Qodrion.Api.Auth;

namespace Qodrion.Api.Data;

/// <summary>
/// QODR-0161 — geçerli isteğin tenant'ı. <see cref="QodrionDbContext"/> bunu tenant'a ait tüm
/// entity'ler için GLOBAL sorgu filtresi olarak uygular: bir endpoint tenant kontrolünü unutsa bile başka
/// tenant'ın satırı okunamaz (savunma derinliği). Tenant yoksa (arka plan servisleri, giriş/kurulum
/// gibi kimliksiz uçlar) filtre uygulanmaz.
/// </summary>
public interface ICurrentTenant
{
    Guid? TenantId { get; }
}

public sealed class HttpContextCurrentTenant(IHttpContextAccessor accessor) : ICurrentTenant
{
    public Guid? TenantId => accessor.HttpContext?.User is { } principal ? principal.GetTenantId() : null;
}
