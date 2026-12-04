using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Projects;
using Qodrion.Api.Scans;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0167 — v6.1 §6/§11: scanMode (Full | Incremental | Differential Lite) ve buildTestEnabled.</summary>
public class ScanModeTests
{
    private static StartScanRequest Request(string? mode = null, bool incremental = false) =>
        new("/p", ScanMode: mode, IncrementalScan: incremental);

    // ---------------- Saf çözümleme ----------------

    [Fact]
    public void ResolveScanMode_DefaultsToFull_AndKeepsTheLegacyIncrementalFlagWorking()
    {
        Assert.Equal((ScanMode.Full, (string?)null), ScanEndpoints.ResolveScanMode(Request(), false, "/p"));
        Assert.Equal((ScanMode.Full, (string?)null), ScanEndpoints.ResolveScanMode(Request("  "), false, "/p"));
        Assert.Equal((ScanMode.Incremental, (string?)null), ScanEndpoints.ResolveScanMode(Request(incremental: true), false, "/p"));
        Assert.Equal((ScanMode.Incremental, (string?)null), ScanEndpoints.ResolveScanMode(Request("Incremental", true), false, "/p"));
    }

    [Theory]
    [InlineData("Full", ScanMode.Full)]
    [InlineData("full", ScanMode.Full)]
    [InlineData("INCREMENTAL", ScanMode.Incremental)]
    public void ResolveScanMode_ParsesModesCaseInsensitively(string value, ScanMode expected) =>
        Assert.Equal((expected, (string?)null), ScanEndpoints.ResolveScanMode(Request(value), false, "/p"));

    [Theory]
    [InlineData("Foo")]
    [InlineData("CommitDiff")]   // Faz 2
    [InlineData("RemotePr")]     // Faz 3
    [InlineData("99")]           // sayısal enum değeri kabul edilmez
    public void ResolveScanMode_RejectsUnknownOrRoadmapModes(string value)
    {
        var (_, error) = ScanEndpoints.ResolveScanMode(Request(value), false, "/p");
        Assert.Contains("Full, Incremental veya Differential", error);
        Assert.Contains("Faz 2", error);
    }

    [Fact]
    public void ResolveScanMode_RejectsAConflictBetweenTheLegacyFlagAndTheMode()
    {
        var (_, error) = ScanEndpoints.ResolveScanMode(Request("Full", incremental: true), false, "/p");
        Assert.Contains("çelişiyor", error);
    }

    [Fact]
    public void ResolveScanMode_Differential_RequiresALocalGitWorkingCopy()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-mode-").FullName;
        try
        {
            // Git yok → pasif
            Assert.Contains(".git bulunamadı", ScanEndpoints.ResolveScanMode(Request("Differential"), false, root).Error);
            // uzak Git URL'si → desteklenmez
            Assert.Contains("yerel Git çalışma kopyası", ScanEndpoints.ResolveScanMode(Request("Differential"), true, null).Error);

            // .git klasörü (normal depo)
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            Assert.Equal((ScanMode.Differential, (string?)null), ScanEndpoints.ResolveScanMode(Request("differential"), false, root));

            // monorepo alt klasörü: .git üst klasörde
            var sub = Directory.CreateDirectory(Path.Combine(root, "services", "api")).FullName;
            Assert.Equal((ScanMode.Differential, (string?)null), ScanEndpoints.ResolveScanMode(Request("Differential"), false, sub));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveScanMode_Differential_AcceptsAGitFile_AsUsedByWorktreesAndSubmodules()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-mode-wt-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, ".git"), "gitdir: /elsewhere/.git/worktrees/x");
            Assert.Null(ScanEndpoints.ResolveScanMode(Request("Differential"), false, root).Error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---------------- HTTP ----------------

    private static async Task<(HttpClient Client, Guid ProjectId)> SetupAsync(CustomWebApplicationFactory factory, string projectPath)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("Qodrion Local", "Admin", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        var created = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("P", projectPath, "Other", "Normal", null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await created.Content.ReadFromJsonAsync<ProjectResponse>();
        return (client, project!.Id);
    }

    private static async Task<string> OutboxScanPayloadAsync(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var row = await db.OutboxMessages.Where(m => m.Queue == RabbitMqOptions.ScanRequestedQueue).SingleAsync();
        return scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector(OutboxPublisher.ProtectorPurpose).Unprotect(row.ProtectedPayload!);
    }

    [Fact]
    public async Task StartScan_Differential_PersistsTheModeAndTravelsToTheWorkerMessage()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-http-diff-");
        Directory.CreateDirectory(Path.Combine(dir.FullName, ".git"));
        try
        {
            using var factory = new CustomWebApplicationFactory();
            var (client, projectId) = await SetupAsync(factory, dir.FullName);

            var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName, ScanMode: "Differential"));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var scan = await response.Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal("Differential", scan!.ScanMode);
            Assert.False(scan.BuildTestEnabled);

            using (var scope = factory.Services.CreateScope())
            {
                var stored = await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().ScanRuns.SingleAsync();
                Assert.Equal(ScanMode.Differential, stored.Mode);
            }

            using var message = JsonDocument.Parse(await OutboxScanPayloadAsync(factory));
            Assert.Equal("Differential", message.RootElement.GetProperty("ScanMode").GetString());
            Assert.Equal(JsonValueKind.Null, message.RootElement.GetProperty("PreviousFileHashes").ValueKind); // Incremental referansı yok
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task StartScan_WithoutAMode_IsFull_AndTheLegacyIncrementalFlagStillMapsToIncremental()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-http-full-");
        try
        {
            using var factory = new CustomWebApplicationFactory();
            var (client, projectId) = await SetupAsync(factory, dir.FullName);

            var full = await (await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName)))
                .Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal("Full", full!.ScanMode);

            var legacy = await (await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName, IncrementalScan: true)))
                .Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal("Incremental", legacy!.ScanMode);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task StartScan_RejectsBadModes_AndDifferentialOutsideAGitFolder_With400AndNothingQueued()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-http-bad-");
        try
        {
            using var factory = new CustomWebApplicationFactory();
            var (client, projectId) = await SetupAsync(factory, dir.FullName);

            var unknown = await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName, ScanMode: "Nope"));
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

            var notGit = await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName, ScanMode: "Differential"));
            Assert.Equal(HttpStatusCode.BadRequest, notGit.StatusCode);
            Assert.Contains(".git bulunamadı", await notGit.Content.ReadAsStringAsync());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            Assert.Empty(await db.ScanRuns.ToListAsync()); // reddedilen istek ScanRun/outbox satırı bırakmaz
            Assert.DoesNotContain(await db.OutboxMessages.ToListAsync(), m => m.Queue == RabbitMqOptions.ScanRequestedQueue); // (proje oluşturma fingerprint mesajı kalır)
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task StartScan_BuildTestEnabled_IsAcceptedAndStored()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-http-bt-");
        try
        {
            using var factory = new CustomWebApplicationFactory();
            var (client, projectId) = await SetupAsync(factory, dir.FullName);

            var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/scans", new StartScanRequest(dir.FullName, BuildTestEnabled: true));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode); // QODR-0173: artık reddedilmez
            var scan = await response.Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.True(scan!.BuildTestEnabled);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            Assert.True((await db.ScanRuns.SingleAsync()).BuildTestEnabled);
            Assert.Contains(await db.OutboxMessages.ToListAsync(), m => m.Queue == RabbitMqOptions.ScanRequestedQueue); // Worker'a iletilmek üzere kuyruğa alındı
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
