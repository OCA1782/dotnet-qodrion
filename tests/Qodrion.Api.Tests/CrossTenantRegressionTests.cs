using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Remediation;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0159 regresyon testleri. MissingTenantClaimTests'in bulduğu iki hata:
/// (1) policy change-request approve/reject uçları tenant kontrolü yapmıyordu
/// (başka bir tenant'ın Admin/Approver'ı, GUID'sini bildiği change-request'i
/// onaylayıp o tenant'ın policy'sini değiştirebiliyordu); (2) boş gövdeli
/// remediation plan isteği 400 yerine NullReferenceException (500) veriyordu.
/// </summary>
public class CrossTenantRegressionTests
{
    private static async Task<(HttpClient client, string adminToken)> CreateClientWithAdminAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return (client, login!.Token);
    }

    private static async Task<string> SeedOtherTenantUserAndLoginAsync(CustomWebApplicationFactory factory, string username, UserRole role)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo-" + username };
            var user = new User
            {
                Id = Guid.NewGuid(),
                TenantId = otherTenant.Id,
                DisplayName = username,
                Username = username,
                PasswordHash = string.Empty,
                Role = role,
                Status = UserStatus.Active,
            };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "Str0ngP@ssw0rd!");
            db.AddRange(otherTenant, user);
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        return (await loginResponse.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task PolicyChangeRequest_ApproveOrReject_ByAnotherTenant_ReturnsNotFoundAndChangesNothing(string action)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy.", null));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var changeRequest = await createResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var otherToken = await SeedOtherTenantUserAndLoginAsync(factory, "other-approver-" + action, UserRole.Approver);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var response = action == "approve"
            ? await client.PostAsync($"/api/policies/change-requests/{changeRequest!.Id}/approve", null)
            : await client.PostAsJsonAsync($"/api/policies/change-requests/{changeRequest!.Id}/reject", new RejectPolicyChangeRequest("Not yours."));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var listed = await client.GetFromJsonAsync<List<PolicyChangeRequestResponse>>("/api/policies/change-requests");
        Assert.Equal("Pending", listed!.Single(r => r.Id == changeRequest.Id).Status);
        var active = await client.GetFromJsonAsync<ActivePolicyResponse>("/api/policies/active");
        Assert.True(active!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"findingIds":[]}""")]
    [InlineData("""{"findingIds":null}""")]
    public async Task CreateRemediationPlan_WithoutFindingIds_ReturnsBadRequestInsteadOfServerError(string body)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsync("/api/remediation-plans", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
