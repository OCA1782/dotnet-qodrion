using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Qodrion.Api.Auth;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0159 — savunma derinliği: geçerli imzalı ve doğru rollü ama
/// `tenant_id` claim'i OLMAYAN bir token, tenant'a bağlı HİÇBİR endpoint'te
/// veriye erişememeli (401). Normal login akışı hep tenant_id'li token ürettiği
/// için bu yollar başka türlü tetiklenemez; bir endpoint'e eklenen yeni kodun
/// bu kontrolü atlaması bu testle yakalanır.
/// </summary>
public class MissingTenantClaimTests
{
    private static readonly Guid AnyId = Guid.NewGuid();

    private const string PackYaml = """
        name: P
        version: "1.0"
        rules:
          - ruleId: QD-X-001
            category: Security
            severity: High
            title: T
            enabled: true
        """;

    public static IEnumerable<object[]> Endpoints()
    {
        object[] E(string method, string url, string role = "Admin", string body = "{}") => [method, url, role, body];
        var g = AnyId;

        // Projects
        yield return E("GET", "/api/projects");
        yield return E("GET", $"/api/projects/{g}");
        yield return E("POST", "/api/projects", body: """{"name":"x","path":"/p","domain":"Other","criticality":"Normal","ignoreRules":[]}""");
        yield return E("PATCH", $"/api/projects/{g}", body: """{"name":"x","domain":"Other","criticality":"Normal","ignoreRules":[]}""");
        yield return E("PATCH", $"/api/projects/{g}/status");
        // Scans
        yield return E("POST", $"/api/projects/{g}/scans");
        yield return E("GET", $"/api/projects/{g}/scans");
        yield return E("GET", $"/api/scans/{g}");
        yield return E("POST", $"/api/scans/{g}/cancel");
        // Findings
        yield return E("GET", $"/api/scans/{g}/findings");
        yield return E("GET", $"/api/scans/{g}/findings/heatmap");
        yield return E("GET", $"/api/findings/{g}");
        yield return E("PATCH", $"/api/findings/{g}/status");
        yield return E("PATCH", $"/api/findings/{g}/assignee");
        // Risk
        yield return E("GET", $"/api/scans/{g}/risk-score");
        yield return E("POST", $"/api/scans/{g}/gate-override", "Approver");
        yield return E("GET", "/api/risk/gate-thresholds");
        yield return E("PATCH", "/api/risk/gate-thresholds", body: """{"warnThreshold":40,"blockThreshold":70}""");
        // Reports
        yield return E("POST", "/api/reports");
        yield return E("GET", $"/api/scans/{g}/reports");
        yield return E("GET", $"/api/reports/{g}");
        yield return E("GET", $"/api/reports/{g}/download");
        yield return E("POST", $"/api/reports/{g}/retry");
        // Remediation
        yield return E("POST", "/api/remediation-plans", body: $$"""{"findingIds":["{{g}}"],"strategy":null}""");
        yield return E("GET", $"/api/remediation-plans/{g}");
        yield return E("POST", $"/api/remediation-plans/{g}/approve", "Approver");
        yield return E("POST", $"/api/remediation-plans/{g}/reject", "Approver");
        yield return E("POST", $"/api/remediation-plans/{g}/dry-run");
        yield return E("GET", $"/api/remediation-plans/{g}/validation-result");
        yield return E("GET", $"/api/patch-runs/{g}");
        // AI
        yield return E("POST", "/api/ai/explain-finding");
        yield return E("POST", "/api/ai/suggest-remediation");
        yield return E("POST", "/api/ai/generate-report-narrative");
        yield return E("POST", "/api/ai/generate-modernization-roadmap");
        yield return E("GET", "/api/ai/prompt-runs", "Approver");
        yield return E("GET", $"/api/ai/prompt-runs/{g}", "Approver");
        yield return E("POST", $"/api/ai/prompt-runs/{g}/mark-review", "Approver");
        yield return E("POST", $"/api/ai/prompt-runs/{g}/resolve-review", "Approver");
        yield return E("GET", "/api/settings/ai-provider");
        yield return E("PUT", "/api/settings/ai-provider", body: """{"provider":"Anthropic","apiKey":"k","model":"m"}""");
        yield return E("DELETE", "/api/settings/ai-provider");
        // Git credentials
        yield return E("GET", "/api/settings/git-credentials");
        yield return E("POST", "/api/settings/git-credentials", body: """{"name":"n","provider":"GitHub","host":"github.com","username":null,"token":"t"}""");
        yield return E("DELETE", $"/api/settings/git-credentials/{g}");
        // Policies
        yield return E("GET", "/api/policies/active");
        yield return E("PATCH", "/api/policies/rules/QD-DOTNET-SEC-001");
        yield return E("POST", "/api/policies/packs", body: PackYaml);
        yield return E("GET", "/api/policies/packs");
        yield return E("POST", $"/api/policies/packs/{g}/activate");
        yield return E("GET", $"/api/policies/packs/{g}/diff");
        yield return E("POST", "/api/policies/packs/preview-diff");
        yield return E("GET", $"/api/policies/packs/{g}/export");
        yield return E("POST", "/api/policies/change-requests");
        yield return E("GET", "/api/policies/change-requests");
        yield return E("POST", $"/api/policies/change-requests/{g}/approve", "Approver");
        yield return E("POST", $"/api/policies/change-requests/{g}/reject", "Approver");
        // Users / audit / agent
        yield return E("GET", "/api/users");
        yield return E("POST", "/api/users");
        yield return E("PATCH", $"/api/users/{g}/role");
        yield return E("PATCH", $"/api/users/{g}/status");
        yield return E("GET", "/api/audit-logs");
        yield return E("GET", "/api/me");
        // Not: GET /api/windows-agent/status bilinçli olarak yok — Agent makine düzeyinde
        // tek, global bir kayıttır (tenant verisi içermez); bkz. WindowsAgentStatus.
    }

    private static string CreateTokenWithoutTenant(CustomWebApplicationFactory factory, string role)
    {
        var jwt = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Name, "tenantless"),
            new Claim(ClaimTypes.Role, role),
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(jwt.Issuer, jwt.Issuer, claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task EveryTenantBoundEndpoint_RejectsTokenWithoutTenantClaim_With401()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var failures = new List<string>();

        foreach (var args in Endpoints())
        {
            var (method, url, role, body) = ((string)args[0], (string)args[1], (string)args[2], (string)args[3]);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateTokenWithoutTenant(factory, role));
            if (method is "POST" or "PUT" or "PATCH")
            {
                request.Content = new StringContent(body, Encoding.UTF8, url.EndsWith("/api/policies/packs") ? "application/x-yaml" : "application/json");
            }

            using var response = await client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                failures.Add($"{method} {url} -> {(int)response.StatusCode}");
            }
        }

        Assert.True(failures.Count == 0, "401 beklenirken farklı dönen endpoint'ler:\n" + string.Join("\n", failures));
    }
}
