using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0163 (Faz 3) — sınır doğrulama, tutarlı hata yanıtı, sözleşme anlık görüntüsü, kaynak hijyeni.</summary>
public class Phase3BoundaryTests
{
    private sealed class ThrowingAuditLogger : IAuditLogger
    {
        public Task LogAsync(Guid tenantId, string action, string entityType, string entityId, Guid? actorId, object? metadata = null) =>
            throw new InvalidOperationException("gizli ayrıntı: connection string vb.");
    }

    private static async Task<HttpClient> AdminClientAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("Qodrion Local", "Admin", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return client;
    }

    // ---------------- DTO doğrulaması ----------------

    [Fact]
    public async Task OverlongFields_AreRejectedWith400_AndAMessage()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(new string('u', 101), "x"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("message").GetString()));
        Assert.True(json.RootElement.TryGetProperty("errors", out var errors));
        Assert.True(errors.TryGetProperty("Username", out _));
    }

    [Fact]
    public async Task HugePassword_CannotBeUsedToBurnCpuInTheHasher()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("T", "A", "admin", new string('p', 100_000)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ValidRequests_StillWork_AfterAddingLimits()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = await AdminClientAsync(factory);
        var response = await client.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------------- Tutarlı hata yanıtı ----------------

    [Fact]
    public async Task UnhandledException_Is500ProblemJson_NotAStackTrace()
    {
        // 1) Normal factory ile admin token al.
        using var normal = new CustomWebApplicationFactory();
        var admin = await AdminClientAsync(normal);
        var token = admin.DefaultRequestHeaders.Authorization!.Parameter!;
        // 2) Aynı DB'yi paylaşan ikinci host'ta audit logger patlar.
        using var throwing = normal.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<IAuditLogger>();
            services.AddScoped<IAuditLogger, ThrowingAuditLogger>();
        }));
        var client = throwing.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var dir = Directory.CreateTempSubdirectory("qodrion-p3-");
        try
        {
            var response = await client.PostAsJsonAsync("/api/projects",
                new { name = "P", path = dir.FullName, domain = "Other", criticality = "Normal", ignoreRules = Array.Empty<string>(), privacyConsent = true });
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain("connection string", body);
            Assert.DoesNotContain("InvalidOperationException", body);
            Assert.DoesNotContain("   at ", body);
            using var json = JsonDocument.Parse(body);
            Assert.Equal(500, json.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Beklenmeyen bir hata oluştu.", json.RootElement.GetProperty("message").GetString());
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task MalformedJsonBody_Is400_NotA500()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var response = await client.PostAsync("/api/auth/login", new StringContent("{ bozuk json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------------- Sözleşme anlık görüntüsü ----------------

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Qodrion.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repo kökü bulunamadı.");
    }

    [Fact]
    public async Task OpenApiDocument_MatchesTheCommittedSnapshot_SoContractDriftIsVisible()
    {
        using var factory = new CustomWebApplicationFactory();
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var live = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        var snapshotPath = Path.Combine(RepoRoot(), "web", "lib", "generated", "openapi.json");

        if (Environment.GetEnvironmentVariable("QODRION_UPDATE_OPENAPI") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            await File.WriteAllTextAsync(snapshotPath, live.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        Assert.True(File.Exists(snapshotPath), "web/lib/generated/openapi.json yok.");
        var committed = JsonNode.Parse(await File.ReadAllTextAsync(snapshotPath))!;
        Assert.True(JsonNode.DeepEquals(live, committed),
            "API sözleşmesi değişti. Güncellemek için: QODRION_UPDATE_OPENAPI=1 dotnet test --filter OpenApiDocument ; ardından `cd web && npm run gen:api`.");
    }

    // ---------------- Kaynak hijyeni: sessiz catch yasağı ----------------

    [Fact]
    public void NoSilentCatchBlocks_EveryEmptyCatchMustExplainWhyItIsSafe()
    {
        // Boş (yalnızca boşluk) catch gövdesi hatayı sessizce yutar. Gövdede en azından bir yorum (gerekçe) şart.
        var emptyCatch = new Regex(@"catch\s*(\([^)]*\))?\s*(when\s*\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                || file.Contains("Migrations"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (Match match in emptyCatch.Matches(text))
            {
                var line = text[..match.Index].Count(c => c == '\n') + 1;
                offenders.Add($"{Path.GetRelativePath(RepoRoot(), file)}:{line}");
            }
        }

        Assert.True(offenders.Count == 0,
            "Gerekçesiz boş catch blokları (içine neden güvenli olduğunu açıklayan bir yorum ekleyin ya da hatayı loglayın):"
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }
}
