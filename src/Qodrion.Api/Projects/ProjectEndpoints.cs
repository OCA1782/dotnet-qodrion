using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Git;
using Qodrion.Api.Messaging;
using Qodrion.Api.Scans;

namespace Qodrion.Api.Projects;

public static class ProjectEndpoints
{
    public static void MapProjectEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/projects").RequireAuthorization();

        // QODR-0095 — daha önce hiçbir tenant filtresi yoktu: herhangi bir
        // authenticated kullanıcı tüm tenant'ların proje listesini/detayını
        // görebiliyordu. Bu, ikinci bir tenant'ın gerçekten var olabildiği
        // bu görevde ilk kez gerçek bir sızıntı haline geliyordu.
        group.MapGet("", async (QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var projects = await db.Projects
                .Where(p => p.TenantId == tenantId)
                .OrderByDescending(p => p.CreatedAtUtc)
                .ToListAsync();
            return Results.Ok(projects.Select(ToResponse));
        }).Produces<IEnumerable<ProjectResponse>>();

        group.MapGet("/{id:guid}", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(id);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(ToResponse(project));
        }).Produces<ProjectResponse>();

        group.MapPost("", async (
            CreateProjectRequest request, QodrionDbContext db, IAuditLogger audit,
            IProjectFingerprintPublisher fingerprintPublisher, GitCredentialResolver gitCredentialResolver,
            IOptions<ScanPathOptions> scanPathOptions, ClaimsPrincipal principal) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return Results.BadRequest(new { message = "Name is required." });
            }

            // QODR-0151 — Path/GitUrl birbirini dışlar: tam olarak biri verilmeli.
            var hasPath = !string.IsNullOrWhiteSpace(request.Path);
            var hasGitUrl = !string.IsNullOrWhiteSpace(request.GitUrl);
            if (hasPath == hasGitUrl)
            {
                return Results.BadRequest(new { message = "Path veya GitUrl alanlarından tam olarak biri verilmelidir." });
            }

            if (!Enum.TryParse<ProjectDomain>(request.Domain, ignoreCase: true, out var domain))
            {
                return Results.BadRequest(new { message = $"Invalid domain: {request.Domain}" });
            }

            if (!Enum.TryParse<ProjectCriticality>(request.Criticality, ignoreCase: true, out var criticality))
            {
                return Results.BadRequest(new { message = $"Invalid criticality: {request.Criticality}" });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            string? authenticatedGitUrl = null;
            string? resolvedLocalPath = null;
            GitProviderKind? gitProvider = null;
            if (hasGitUrl)
            {
                if (!Uri.TryCreate(request.GitUrl, UriKind.Absolute, out var gitUri) || gitUri.Scheme != Uri.UriSchemeHttps)
                {
                    return Results.BadRequest(new { message = "GitUrl geçerli bir HTTPS URL'si olmalıdır." });
                }

                if (request.GitCredentialId is { } credentialId)
                {
                    var credential = await db.TenantGitCredentials
                        .FirstOrDefaultAsync(c => c.Id == credentialId && c.TenantId == tenantId);
                    if (credential is null)
                    {
                        return Results.NotFound(new { message = "Git credential bulunamadı." });
                    }
                    gitProvider = credential.Provider;
                }

                var (resolveStatus, resolvedUrl) = await gitCredentialResolver.ResolveAuthenticatedUrlAsync(
                    tenantId, request.GitCredentialId, request.GitUrl!, CancellationToken.None);
                if (resolveStatus == GitCredentialResolver.ResolveStatus.CredentialNotFound)
                {
                    return Results.NotFound(new { message = "Git credential bulunamadı." });
                }

                // QODR-0155 — bir credential yalnızca kaydedildiği host için
                // kullanılabilir (bkz. `TenantGitCredential.Host`); başka bir
                // host'a kullanılmaya çalışılırsa token asla o URL'ye gömülmez.
                if (resolveStatus == GitCredentialResolver.ResolveStatus.HostMismatch)
                {
                    return Results.BadRequest(new
                    {
                        message = "Seçili Git kimlik bilgisi bu repo'nun host'u için kayıtlı değil. " +
                            "Settings → Git Kimlik Bilgileri'nde bu host için yeni bir kimlik bilgisi ekleyin.",
                    });
                }

                authenticatedGitUrl = resolvedUrl;
            }
            else
            {
                // QODR-0154 — kullanıcı ham host (Windows) yolunu yazar; Api bunu
                // QODRION_SCAN_ROOT mount'una göre container-side yola çevirir.
                var (pathOk, resolved, pathError) = HostPathResolver.ResolveInRoots(scanPathOptions.Value.Roots(), request.Path!);
                if (!pathOk)
                {
                    return Results.BadRequest(new { message = pathError });
                }

                if (!Directory.Exists(resolved))
                {
                    return Results.BadRequest(new { message = "Path not found or inaccessible." });
                }

                resolvedLocalPath = resolved;
            }

            var project = new Project
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = request.Name,
                LocalPathHash = hasPath ? HashPath(request.Path!) : null,
                GitRepoUrlHash = hasGitUrl ? HashPath(request.GitUrl!) : null,
                GitProvider = gitProvider,
                GitCredentialId = request.GitCredentialId,
                Domain = domain,
                Criticality = criticality,
                IgnoreRulesJson = request.IgnoreRules is { Count: > 0 } ? JsonSerializer.Serialize(request.IgnoreRules) : null,
            };

            db.Projects.Add(project);
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "ProjectCreated", nameof(Project), project.Id.ToString(),
                principal.GetUserId(), metadata: new { project.Name, Domain = domain.ToString(), Criticality = criticality.ToString() });

            // Gerçek path/GitUrl yalnızca burada, kuyruk mesajında taşınır; DB'ye asla yazılmaz.
            await fingerprintPublisher.PublishAsync(new ProjectFingerprintRequested(
                project.Id, resolvedLocalPath ?? "", request.IgnoreRules?.ToArray() ?? [], authenticatedGitUrl, request.GitRef));

            return Results.Created($"/api/projects/{project.Id}", ToResponse(project));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        group.MapPatch("/{id:guid}", async (
            Guid id, UpdateProjectRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return Results.BadRequest(new { message = "Name is required." });
            }

            if (!Enum.TryParse<ProjectDomain>(request.Domain, ignoreCase: true, out var domain))
            {
                return Results.BadRequest(new { message = $"Invalid domain: {request.Domain}" });
            }

            if (!Enum.TryParse<ProjectCriticality>(request.Criticality, ignoreCase: true, out var criticality))
            {
                return Results.BadRequest(new { message = $"Invalid criticality: {request.Criticality}" });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(id);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var previousName = project.Name;
            var previousDomain = project.Domain.ToString();
            var previousCriticality = project.Criticality.ToString();

            project.Name = request.Name;
            project.Domain = domain;
            project.Criticality = criticality;
            project.IgnoreRulesJson = request.IgnoreRules is { Count: > 0 } ? JsonSerializer.Serialize(request.IgnoreRules) : null;
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "ProjectUpdated", nameof(Project), project.Id.ToString(),
                principal.GetUserId(), metadata: new
                {
                    NameFrom = previousName, NameTo = project.Name,
                    DomainFrom = previousDomain, DomainTo = project.Domain.ToString(),
                    CriticalityFrom = previousCriticality, CriticalityTo = project.Criticality.ToString(),
                });

            return Results.Ok(ToResponse(project));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        group.MapPatch("/{id:guid}/status", async (
            Guid id, UpdateProjectStatusRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (!Enum.TryParse<ProjectStatus>(request.Status, ignoreCase: true, out var status))
            {
                return Results.BadRequest(new { message = $"Invalid status: {request.Status}" });
            }

            var project = await db.Projects.FindAsync(id);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var previousStatus = project.Status.ToString();
            project.Status = status;
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "ProjectStatusChanged", nameof(Project), project.Id.ToString(),
                principal.GetUserId(), metadata: new { From = previousStatus, To = project.Status.ToString() });

            return Results.Ok(ToResponse(project));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // Kalıcı silme: projeyle birlikte taramaları, bulguları, raporları ve düzeltme planları da gider
        // (veritabanı cascade). Geri alınamadığı için yalnızca Admin; geri alınabilir alternatif "Arşivle"dir.
        group.MapDelete("/{id:guid}", async (
            Guid id, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(id);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            // Bağımlıları izlemeye al: EF silmeyi sıraya koyar (DB cascade yoksa da tutarlı); derin tablolar DB cascade ile gider.
            var scans = await db.ScanRuns.Where(s => s.ProjectId == id).ToListAsync();
            var snapshots = await db.RepositorySnapshots.Where(r => r.ProjectId == id).ToListAsync();
            var scanCount = scans.Count;
            var name = project.Name;

            var scanIds = scans.Select(x => x.Id).ToList();
            var findingIds = (await db.Findings.Where(f => scanIds.Contains(f.ScanRunId)).Select(f => f.Id).ToListAsync()).ToHashSet();

            // Bulgulara dayanan ama proje/tarama FK'si olmayan kayıtlar (AI denetim kayıtları, düzeltme planları) veritabanı
            // cascade'iyle gitmez; yetim kalmasın diye açıkça silinir. FindingIdsJson'daki herhangi bir bulgu bu projeye aitse kayıt bu projenindir.
            static bool BelongsTo(string findingIdsJson, HashSet<Guid> ids) =>
                Ai.AiEndpoints.ParseFindingIds(findingIdsJson).Any(ids.Contains);

            var promptRuns = (await db.PromptRuns.Where(p => p.TenantId == tenantId).ToListAsync())
                .Where(p => BelongsTo(p.FindingIdsJson, findingIds)).ToList();
            var plans = (await db.RemediationPlans.Where(p => p.TenantId == tenantId).ToListAsync())
                .Where(p => BelongsTo(p.FindingIdsJson, findingIds)).ToList();
            var planIds = plans.Select(p => p.Id).ToList();
            var patchRuns = await db.PatchRuns.Where(p => planIds.Contains(p.RemediationPlanId)).ToListAsync();
            var approvals = await db.GovernanceApprovals
                .Where(a => a.EntityType == GovernanceEntityType.RemediationPlan && planIds.Contains(a.EntityId)).ToListAsync();
            var reports = await db.Reports.Where(r => scanIds.Contains(r.ScanRunId)).ToListAsync();

            // Diskteki dosyalar (rapor çıktıları, patch diff'leri) veritabanı kaydı silinince kaybolmaz; kayıt silindikten sonra temizlenir.
            var filesToDelete = reports.Select(r => r.FilePath).Concat(patchRuns.Select(p => p.DiffRef))
                .Where(f => !string.IsNullOrWhiteSpace(f)).Cast<string>().ToList();

            db.PromptRuns.RemoveRange(promptRuns);
            db.GovernanceApprovals.RemoveRange(approvals);
            db.PatchRuns.RemoveRange(patchRuns);
            db.RemediationPlans.RemoveRange(plans);
            db.ScanRuns.RemoveRange(scans);
            db.RepositorySnapshots.RemoveRange(snapshots);
            db.Projects.Remove(project);
            await db.SaveChangesAsync();

            foreach (var file in filesToDelete)
            {
                try { File.Delete(file); } catch (Exception) { /* dosya zaten yok/erişilemiyor: kayıt silindi, devam */ }
            }

            await audit.LogAsync(tenantId, "ProjectDeleted", nameof(Project), id.ToString(),
                principal.GetUserId(), metadata: new
                {
                    Name = name, ScanCount = scanCount, ReportCount = reports.Count, RemediationPlanCount = plans.Count,
                    AiRecordCount = promptRuns.Count,
                });

            return Results.NoContent();
        }).RequireAuthorization(Policies.AdminOnly);
    }

    private static ProjectResponse ToResponse(Project project) => new(
        project.Id, project.Name, project.Domain.ToString(), project.Criticality.ToString(),
        project.TechStackJson, project.CreatedAtUtc, project.GitProvider?.ToString(), project.GitRepoUrlHash is not null,
        project.Status.ToString(),
        project.IgnoreRulesJson is not null ? JsonSerializer.Deserialize<List<string>>(project.IgnoreRulesJson) : null);

    private static string HashPath(string path)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(path));
        return Convert.ToHexString(bytes);
    }
}
