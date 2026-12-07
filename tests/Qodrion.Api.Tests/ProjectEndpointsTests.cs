using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Ai;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Projects;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class ProjectEndpointsTests
{
    private static async Task<(HttpClient client, string adminToken)> CreateClientWithAdminAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();

        return (client, login!.Token);
    }

    /// <summary>QODR-0095 — see `UserEndpointsTests.SeedOtherTenantAdminAndLoginAsync` for the same pattern.</summary>
    private static async Task<string> SeedOtherTenantAdminAndLoginAsync(CustomWebApplicationFactory factory, string username)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
        var hasher = new PasswordHasher<User>();
        var otherAdmin = new User
        {
            Id = Guid.NewGuid(),
            TenantId = otherTenant.Id,
            DisplayName = "Other Admin",
            Username = username,
            PasswordHash = string.Empty,
            Role = UserRole.Admin,
            Status = UserStatus.Active,
        };
        otherAdmin.PasswordHash = hasher.HashPassword(otherAdmin, "Str0ngP@ssw0rd!");

        db.AddRange(otherTenant, otherAdmin);
        await db.SaveChangesAsync();

        var client = factory.CreateClient();
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    [Fact]
    public async Task Admin_CanCreateAndListProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Sample Project", tempDir.FullName, "Fintech", "High", ["bin", "obj"]));
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Sample Project", created!.Name);
            Assert.Null(created.TechStackJson);

            var listResponse = await client.GetAsync("/api/projects");
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var projects = await listResponse.Content.ReadFromJsonAsync<List<ProjectResponse>>();
            Assert.Contains(projects!, p => p.Name == "Sample Project");

            var detailResponse = await client.GetAsync($"/api/projects/{created.Id}");
            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);

            var logsResponse = await client.GetAsync("/api/audit-logs?action=ProjectCreated");
            var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
            Assert.Single(logs!);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task CreateProject_WithNonExistentPath_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Bad Project", @"C:\this\path\does\not\exist\qodrion", "Other", "Normal", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_CanListButCannotCreateProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Viewer One", "viewer1", "Str0ngP@ssw0rd!", "Viewer"));
        var viewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("viewer1", "Str0ngP@ssw0rd!"));
        var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

        var listResponse = await client.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Viewer Project", tempDir.FullName, "Other", "Low", null));
            Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task ListAndGetProject_DoNotLeakAnotherTenantsProjects()
    {
        // QODR-0095 — before this fix, GET /api/projects had no tenant
        // filter at all and GET /api/projects/{id} had no tenant check
        // (FindAsync(id) alone) — any authenticated user could list or
        // fetch any other tenant's projects.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-proj");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var otherCreateResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Other Tenant Project", tempDir.FullName, "Other", "Low", null));
            var otherProject = await otherCreateResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var listResponse = await client.GetAsync("/api/projects");
            var projects = await listResponse.Content.ReadFromJsonAsync<List<ProjectResponse>>();
            Assert.DoesNotContain(projects!, p => p.Name == "Other Tenant Project");

            var detailResponse = await client.GetAsync($"/api/projects/{otherProject!.Id}");
            Assert.Equal(HttpStatusCode.NotFound, detailResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task Admin_CanArchiveAndReactivateProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Archivable Project", tempDir.FullName, "Other", "Normal", null));
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Active", created!.Status);

            var archiveResponse = await client.PatchAsJsonAsync($"/api/projects/{created.Id}/status",
                new UpdateProjectStatusRequest("Archived"));
            Assert.Equal(HttpStatusCode.OK, archiveResponse.StatusCode);
            var archived = await archiveResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Archived", archived!.Status);

            var reactivateResponse = await client.PatchAsJsonAsync($"/api/projects/{created.Id}/status",
                new UpdateProjectStatusRequest("Active"));
            var reactivated = await reactivateResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Active", reactivated!.Status);

            var logsResponse = await client.GetAsync("/api/audit-logs?action=ProjectStatusChanged");
            var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
            Assert.Equal(2, logs!.Count);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task UpdateProjectStatus_WithInvalidValue_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Status Test Project", tempDir.FullName, "Other", "Normal", null));
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            var response = await client.PatchAsJsonAsync($"/api/projects/{created!.Id}/status",
                new UpdateProjectStatusRequest("NotARealStatus"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task Viewer_CannotArchiveProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Viewer Archive Project", tempDir.FullName, "Other", "Normal", null));
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            await client.PostAsJsonAsync("/api/users",
                new CreateUserRequest("Viewer Two", "viewer2", "Str0ngP@ssw0rd!", "Viewer"));
            var viewerLogin = await client.PostAsJsonAsync("/api/auth/login",
                new LoginRequest("viewer2", "Str0ngP@ssw0rd!"));
            var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

            var response = await client.PatchAsJsonAsync($"/api/projects/{created!.Id}/status",
                new UpdateProjectStatusRequest("Archived"));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task Admin_CanUpdateProjectFields()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Original Name", tempDir.FullName, "Other", "Low", ["bin"]));
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            var updateResponse = await client.PatchAsJsonAsync($"/api/projects/{created!.Id}",
                new UpdateProjectRequest("Renamed Project", "Fintech", "Critical", ["bin", "obj", "node_modules"]));
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            var updated = await updateResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Renamed Project", updated!.Name);
            Assert.Equal("Fintech", updated.Domain);
            Assert.Equal("Critical", updated.Criticality);
            Assert.Equal(["bin", "obj", "node_modules"], updated.IgnoreRules);

            var logsResponse = await client.GetAsync("/api/audit-logs?action=ProjectUpdated");
            var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
            Assert.Single(logs!);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task UpdateProject_ForAnotherTenantsProject_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-update");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var otherCreateResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Other Tenant Editable", tempDir.FullName, "Other", "Low", null));
            var otherProject = await otherCreateResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var updateResponse = await client.PatchAsJsonAsync($"/api/projects/{otherProject!.Id}",
                new UpdateProjectRequest("Hijacked Name", "Other", "Low", null));
            Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }
    [Fact]
    public async Task DeleteProject_AdminDeletesWithScans_OthersCannot()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var created = await (await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("To Delete", tempDir.FullName, "Other", "Low", null)))
                .Content.ReadFromJsonAsync<ProjectResponse>();

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                db.ScanRuns.Add(new ScanRun { Id = Guid.NewGuid(), ProjectId = created!.Id });
                await db.SaveChangesAsync();
            }

            // başka kiracının admini silemez (404, bilgi sızdırmaz)
            var otherToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-delete");
            var otherClient = factory.CreateClient();
            otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
            Assert.Equal(HttpStatusCode.NotFound, (await otherClient.DeleteAsync($"/api/projects/{created!.Id}")).StatusCode);

            // Viewer silemez
            await client.PostAsJsonAsync("/api/users", new CreateUserRequest("Viewer Del", "viewerdel", "Str0ngP@ssw0rd!", "Viewer"));
            var viewerToken = (await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewerdel", "Str0ngP@ssw0rd!")))
                .Content.ReadFromJsonAsync<LoginResponse>())!.Token;
            var viewerClient = factory.CreateClient();
            viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.DeleteAsync($"/api/projects/{created.Id}")).StatusCode);

            // Admin siler: 204, proje ve taramaları gider, audit kaydı düşer, ikinci silme 404
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/projects/{created.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{created.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/projects/{created.Id}")).StatusCode);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                Assert.False(db.ScanRuns.Any(s => s.ProjectId == created.Id));
            }

            var logs = await (await client.GetAsync("/api/audit-logs?action=ProjectDeleted"))
                .Content.ReadFromJsonAsync<List<AuditLogResponse>>();
            Assert.Single(logs!);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task DeleteProject_RemovesItsAiRecords_AndListShowsSourceOrOrphan()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var created = (await (await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("AI Source", tempDir.FullName, "Other", "Low", null)))
                .Content.ReadFromJsonAsync<ProjectResponse>())!;

            Guid linkedRunId, orphanRunId, planId;
            var reportFile = Path.Combine(tempDir.FullName, "report.md");
            await File.WriteAllTextAsync(reportFile, "x");
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var tenantId = db.Projects.IgnoreQueryFilters().Single(p => p.Id == created.Id).TenantId;
                var scan = new ScanRun { Id = Guid.NewGuid(), ProjectId = created.Id, Status = ScanStatus.Completed };
                var finding = new Finding
                {
                    Id = Guid.NewGuid(), ScanRunId = scan.Id, RuleId = "QD-X", Title = "t",
                    Category = FindingCategory.Security, Severity = FindingSeverity.High, Confidence = FindingConfidence.High,
                    FilePath = "a.cs", EvidenceType = "regex-match", AnalyzerName = "a", AnalyzerVersion = "1",
                };
                db.ScanRuns.Add(scan);
                db.Findings.Add(finding);
                PromptRun Run(Guid findingId, string reason) => new()
                {
                    Id = Guid.NewGuid(), TenantId = tenantId, FindingIdsJson = $"[\"{findingId}\"]",
                    TemplateId = "GenerateReportNarrative", TemplateVersion = "1", Model = "stub",
                    ContextHash = "c", ResponseHash = "r", Status = PromptRunStatus.NeedsReview, ReviewReason = reason,
                };
                var linked = Run(finding.Id, "neden");
                var orphan = Run(Guid.NewGuid(), "yetim");
                db.PromptRuns.AddRange(linked, orphan);
                var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenantId, FindingIdsJson = $"[\"{finding.Id}\"]" };
                db.RemediationPlans.Add(plan);
                db.GovernanceApprovals.Add(new GovernanceApproval
                {
                    Id = Guid.NewGuid(), TenantId = tenantId, EntityType = GovernanceEntityType.RemediationPlan, EntityId = plan.Id,
                });
                db.Reports.Add(new Report { Id = Guid.NewGuid(), ScanRunId = scan.Id, FilePath = reportFile });
                planId = plan.Id;
                await db.SaveChangesAsync();
                linkedRunId = linked.Id;
                orphanRunId = orphan.Id;
            }

            var runs = (await (await client.GetAsync("/api/ai/prompt-runs")).Content.ReadFromJsonAsync<List<PromptRunResponse>>())!;
            var linkedDto = runs.Single(r => r.Id == linkedRunId);
            Assert.Equal("AI Source", linkedDto.ProjectName);
            Assert.Equal("neden", linkedDto.ReviewReason);
            Assert.Null(runs.Single(r => r.Id == orphanRunId).ProjectId);

            var detail = (await (await client.GetAsync($"/api/ai/prompt-runs/{linkedRunId}/detail")).Content.ReadFromJsonAsync<PromptRunDetailResponse>())!;
            Assert.Equal(1, detail.FindingCount);
            Assert.Equal("QD-X", detail.Findings.Single().RuleId);
            Assert.Equal("AI Source", detail.Run.ProjectName);

            // arşivlenen projenin AI kayıtları varsayılan listeden gizlenir, "includeArchived" ile görünür
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/projects/{created.Id}/status", new UpdateProjectStatusRequest("Archived"))).StatusCode);
            runs = (await (await client.GetAsync("/api/ai/prompt-runs")).Content.ReadFromJsonAsync<List<PromptRunResponse>>())!;
            Assert.DoesNotContain(runs, r => r.Id == linkedRunId);
            runs = (await (await client.GetAsync("/api/ai/prompt-runs?includeArchived=true")).Content.ReadFromJsonAsync<List<PromptRunResponse>>())!;
            Assert.True(runs.Single(r => r.Id == linkedRunId).ProjectArchived);
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/projects/{created.Id}/status", new UpdateProjectStatusRequest("Active"))).StatusCode);

            // bir AI kaydı tek başına silinebilir (Admin)
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/ai/prompt-runs/{orphanRunId}")).StatusCode);

            // proje silinince AI kaydı, düzeltme planı, onaylar ve rapor dosyası da gider
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/projects/{created.Id}")).StatusCode);
            runs = (await (await client.GetAsync("/api/ai/prompt-runs?includeArchived=true")).Content.ReadFromJsonAsync<List<PromptRunResponse>>())!;
            Assert.Empty(runs);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                Assert.False(db.RemediationPlans.IgnoreQueryFilters().Any(p => p.Id == planId));
                Assert.False(db.GovernanceApprovals.IgnoreQueryFilters().Any(a => a.EntityId == planId));
                Assert.False(db.Reports.IgnoreQueryFilters().Any());
            }
            Assert.False(File.Exists(reportFile));
        }
        finally
        {
            tempDir.Delete();
        }
    }
}
