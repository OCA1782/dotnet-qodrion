using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Projects;

/// <summary>QODR-0151 — `Path`/`GitUrl` birbirini dışlar (bkz. `ScanEndpoints`'teki aynı desen).</summary>
public record CreateProjectRequest(
    [property: StringLength(200)] string Name,
    [property: StringLength(1000)] string? Path,
    [property: StringLength(50)] string Domain,
    [property: StringLength(50)] string Criticality,
    List<string>? IgnoreRules,
    [property: StringLength(2000)] string? GitUrl = null,
    [property: StringLength(255)] string? GitRef = null,
    Guid? GitCredentialId = null);

public record ProjectResponse(
    Guid Id,
    string Name,
    string Domain,
    string Criticality,
    string? TechStackJson,
    DateTime CreatedAtUtc,
    string? GitProvider = null,
    bool IsGitSourced = false,
    string Status = "Active",
    List<string>? IgnoreRules = null);

/// <summary>QODR-0152 — Path/GitUrl kasıtlı olarak yok: bir projenin kaynağı oluşturulduktan sonra değiştirilemez.</summary>
public record UpdateProjectRequest([property: StringLength(200)] string Name, [property: StringLength(50)] string Domain, [property: StringLength(50)] string Criticality, List<string>? IgnoreRules);

public record UpdateProjectStatusRequest([property: StringLength(50)] string Status);
