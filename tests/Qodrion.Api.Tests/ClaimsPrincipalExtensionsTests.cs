using System.Security.Claims;
using Qodrion.Api.Auth;
using Xunit;

namespace Qodrion.Api.Tests;

public class ClaimsPrincipalExtensionsTests
{
    private static ClaimsPrincipal MakePrincipal(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "TestAuth"));

    [Fact]
    public void GetTenantId_WithValidClaim_ReturnsGuid()
    {
        var tenantId = Guid.NewGuid();
        var principal = MakePrincipal(new Claim("tenant_id", tenantId.ToString()));

        Assert.Equal(tenantId, principal.GetTenantId());
    }

    [Fact]
    public void GetTenantId_WithoutClaim_ReturnsNull()
    {
        var principal = MakePrincipal(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()));

        Assert.Null(principal.GetTenantId());
    }

    [Fact]
    public void GetTenantId_WithMalformedClaim_ReturnsNull()
    {
        var principal = MakePrincipal(new Claim("tenant_id", "not-a-guid"));

        Assert.Null(principal.GetTenantId());
    }
}
