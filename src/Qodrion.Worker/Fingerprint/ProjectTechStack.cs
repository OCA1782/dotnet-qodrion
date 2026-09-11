namespace Qodrion.Worker.Fingerprint;

public record ProjectTechStack(
    bool HasSolutionFile,
    bool HasCsProj,
    bool HasWebConfig,
    bool HasPackagesConfig,
    bool HasDockerfile,
    string ProjectType);

public record FingerprintScanResult(bool Supported, string? Reason, ProjectTechStack? TechStack);
