using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.PolicyLite;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0040 — Sprint 5'in Ana İşler listesindeki "suppression expiry,
/// audit log" maddeleri zaten tamamlanmıştı (QODR-0029/QODR-0010'da).
/// Bu test, bu sprintte eklenen yeni `PolicyRuleDisabled`/
/// `PolicyRuleEnabled` event'lerinin, mevcut genel audit log
/// altyapısına (hiçbir kod değişikliği gerekmeden) sorunsuz oturduğunu
/// kanıtlar — hem tekil action filtresiyle (QODR-0038'de zaten test
/// edildi) hem de heterojen event tipleriyle bir arada listelenerek.
/// </summary>
public class AuditLogPolicyConsolidationTests
{
    [Fact]
    public async Task AuditLog_ListsPolicyEventsAlongsideOtherEventTypes_WithoutInterference()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var adminToken = (await loginResponse.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Consolidation test"));
        await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(true, null));

        var response = await client.GetAsync("/api/audit-logs");
        var logs = await response.Content.ReadFromJsonAsync<List<AuditLogResponse>>();

        // first-admin-setup'ın kendi UserCreated event'i + iki policy event'i
        // aynı genel listede, birbirini bozmadan görünür.
        Assert.Contains(logs!, l => l.Action == "UserCreated");
        Assert.Contains(logs!, l => l.Action == "PolicyRuleDisabled");
        Assert.Contains(logs!, l => l.Action == "PolicyRuleEnabled");
        Assert.Equal(3, logs!.Count);

        // Zaman sırası korunuyor (en yeni önce, AuditEndpoints'in mevcut sıralaması).
        Assert.Equal("PolicyRuleEnabled", logs[0].Action);
        Assert.Equal("PolicyRuleDisabled", logs[1].Action);
        Assert.Equal("UserCreated", logs[2].Action);
    }
}
