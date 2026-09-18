using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;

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
                .Select(p => new ProjectResponse(p.Id, p.Name, p.Domain.ToString(), p.Criticality.ToString(), p.TechStackJson, p.CreatedAtUtc))
                .ToListAsync();
            return Results.Ok(projects);
        });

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

            return Results.Ok(new ProjectResponse(
                project.Id, project.Name, project.Domain.ToString(), project.Criticality.ToString(),
                project.TechStackJson, project.CreatedAtUtc));
        });

        group.MapPost("", async (CreateProjectRequest request, QodrionDbContext db, IAuditLogger audit, IProjectFingerprintPublisher fingerprintPublisher, ClaimsPrincipal principal) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Path))
            {
                return Results.BadRequest(new { message = "Name and path are required." });
            }

            if (!Directory.Exists(request.Path))
            {
                return Results.BadRequest(new { message = "Path not found or inaccessible." });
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

            var project = new Project
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = request.Name,
                LocalPathHash = HashPath(request.Path),
                Domain = domain,
                Criticality = criticality,
                IgnoreRulesJson = request.IgnoreRules is { Count: > 0 } ? JsonSerializer.Serialize(request.IgnoreRules) : null,
            };

            db.Projects.Add(project);
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "ProjectCreated", nameof(Project), project.Id.ToString(),
                principal.GetUserId(), metadata: new { project.Name, Domain = domain.ToString(), Criticality = criticality.ToString() });

            // Gerçek path yalnızca burada, kuyruk mesajında taşınır; DB'ye asla yazılmaz.
            await fingerprintPublisher.PublishAsync(new ProjectFingerprintRequested(
                project.Id, request.Path, request.IgnoreRules?.ToArray() ?? []));

            return Results.Created($"/api/projects/{project.Id}", new ProjectResponse(
                project.Id, project.Name, project.Domain.ToString(), project.Criticality.ToString(),
                project.TechStackJson, project.CreatedAtUtc));
        }).RequireAuthorization(Policies.AdminOrReviewer);
    }

    private static string HashPath(string path)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(path));
        return Convert.ToHexString(bytes);
    }
}
