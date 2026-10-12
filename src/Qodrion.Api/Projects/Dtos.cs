namespace Qodrion.Api.Projects;

/// <summary>QODR-0151 — `Path`/`GitUrl` birbirini dışlar (bkz. `ScanEndpoints`'teki aynı desen).</summary>
public record CreateProjectRequest(
    string Name,
    string? Path,
    string Domain,
    string Criticality,
    List<string>? IgnoreRules,
    string? GitUrl = null,
    string? GitRef = null,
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
public record UpdateProjectRequest(string Name, string Domain, string Criticality, List<string>? IgnoreRules);

public record UpdateProjectStatusRequest(string Status);
