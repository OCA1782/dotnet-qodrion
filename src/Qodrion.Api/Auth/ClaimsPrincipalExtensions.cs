using System.Security.Claims;

namespace Qodrion.Api.Auth;

public static class ClaimsPrincipalExtensions
{
    public static Guid? GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");

        return Guid.TryParse(value, out var id) ? id : null;
    }

    /// <summary>
    /// QODR-0094 — `JwtTokenService`'in her token'a eklediği `"tenant_id"`
    /// claim'inden çağıranın gerçek tenant'ını çözer. Daha önce birçok
    /// endpoint bunun yerine `db.Tenants.FirstAsync()` (tablodaki ilk/
    /// herhangi bir tenant) kullanıyordu — tek tenant'lı MVP'de bu
    /// yanlışlıkla doğru sonuç veriyordu, ama çağıranın gerçek üyeliğine
    /// dayanmıyordu.
    /// </summary>
    public static Guid? GetTenantId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirstValue("tenant_id");
        return Guid.TryParse(value, out var id) ? id : null;
    }
}
