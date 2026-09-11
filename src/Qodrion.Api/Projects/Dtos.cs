namespace Qodrion.Api.Projects;

public record CreateProjectRequest(
    string Name,
    string Path,
    string Domain,
    string Criticality,
    List<string>? IgnoreRules);

public record ProjectResponse(
    Guid Id,
    string Name,
    string Domain,
    string Criticality,
    string? TechStackJson,
    DateTime CreatedAtUtc);
