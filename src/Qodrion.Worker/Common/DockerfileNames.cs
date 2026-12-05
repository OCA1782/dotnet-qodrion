namespace Qodrion.Worker.Common;

/// <summary>
/// QODR-0179 — Dockerfile adlandırma kalıpları. Yalnızca tam adı "Dockerfile" olan dosyalar taranıyordu; gerçek depolar sık sık
/// <c>Dockerfile.prod</c>, <c>api.Dockerfile</c>, <c>docker/Dockerfile.worker</c> kullanır (bunlar sessizce atlanıyordu).
/// </summary>
public static class DockerfileNames
{
    public static bool IsDockerfile(string filePath)
    {
        var name = Path.GetFileName(filePath);
        return name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Dockerfile.", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Dockerfile", StringComparison.OrdinalIgnoreCase);
    }
}
