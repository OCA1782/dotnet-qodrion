using Qodrion.Api.Scans;
using Xunit;

namespace Qodrion.Api.Tests;

public class HostPathResolverTests
{
    [Fact]
    public void Resolve_WindowsPathUnderHostRoot_TranslatesToContainerPath()
    {
        var (ok, resolved, error) = HostPathResolver.Resolve("C:/PROJECTS", @"C:\PROJECTS\center-service");

        Assert.True(ok);
        Assert.Equal("/host-projects/center-service", resolved);
        Assert.Null(error);
    }

    [Fact]
    public void Resolve_IsCaseInsensitiveOnDriveAndRoot()
    {
        var (ok, resolved, _) = HostPathResolver.Resolve("c:/projects", @"C:\PROJECTS\Center-Service");

        Assert.True(ok);
        Assert.Equal("/host-projects/Center-Service", resolved);
    }

    [Fact]
    public void Resolve_PathEqualToHostRoot_ResolvesToMountRoot()
    {
        var (ok, resolved, _) = HostPathResolver.Resolve("C:/PROJECTS", @"C:\PROJECTS");

        Assert.True(ok);
        Assert.Equal("/host-projects", resolved);
    }

    [Fact]
    public void Resolve_WindowsPathOutsideHostRoot_ReturnsClearError()
    {
        var (ok, resolved, error) = HostPathResolver.Resolve("C:/PROJECTS", @"D:\OtherDrive\project");

        Assert.False(ok);
        Assert.Null(resolved);
        Assert.Contains("QODRION_SCAN_ROOT", error);
    }

    [Fact]
    public void Resolve_AlreadyContainerNativePath_PassesThroughUnchanged()
    {
        var (ok, resolved, _) = HostPathResolver.Resolve("C:/PROJECTS", "/host-projects/center-service");

        Assert.True(ok);
        Assert.Equal("/host-projects/center-service", resolved);
    }

    [Fact]
    public void Resolve_HostRootNotConfigured_PassesPathThroughUnchanged()
    {
        // Testlerde/host-mount kullanılmayan kurulumlarda eski davranış korunur.
        var (ok, resolved, error) = HostPathResolver.Resolve(null, @"C:\Temp\some-test-dir");

        Assert.True(ok);
        Assert.Equal(@"C:\Temp\some-test-dir", resolved);
        Assert.Null(error);
    }

    // QODR-0155 — eski sürüm ham string `StartsWith` kullanıyordu: aşağıdaki
    // dört senaryo o sürümde ya kök dışına çıkışa (traversal) ya da yanlışlıkla
    // bir kardeş dizine izin vermeye (sibling bypass) yol açıyordu.

    [Fact]
    public void Resolve_PathWithDotDotEscapingHostRoot_ReturnsClearError()
    {
        var (ok, resolved, error) = HostPathResolver.Resolve("C:/PROJECTS", @"C:\PROJECTS\..\etc");

        Assert.False(ok);
        Assert.Null(resolved);
        Assert.Contains("QODRION_SCAN_ROOT", error);
    }

    [Fact]
    public void Resolve_SiblingDirectoryWithRootAsPrefix_IsRejected()
    {
        // "C:/PROJECTSFOO", "C:/PROJECTS" kökünün bir alt dizini DEĞİL, kardeşidir.
        var (ok, resolved, error) = HostPathResolver.Resolve("C:/PROJECTS", @"C:\PROJECTSFOO\x");

        Assert.False(ok);
        Assert.Null(resolved);
        Assert.Contains("QODRION_SCAN_ROOT", error);
    }

    [Fact]
    public void Resolve_ContainerNativePathWithDotDotEscapingMountRoot_IsRejected()
    {
        var (ok, resolved, _) = HostPathResolver.Resolve("C:/PROJECTS", "/host-projects/../etc/passwd");

        Assert.False(ok);
        Assert.Null(resolved);
    }

    [Fact]
    public void Resolve_ContainerNativePathWithDotDotStayingInsideMountRoot_Translates()
    {
        // Mount kökü İÇİNDE kalan bir ".." gezinmesi hâlâ meşrudur (ör. relatif bir link).
        var (ok, resolved, _) = HostPathResolver.Resolve("C:/PROJECTS", "/host-projects/sub/../center-service");

        Assert.True(ok);
        Assert.Equal("/host-projects/center-service", resolved);
    }

    [Fact]
    public void Resolve_HostPathWithDotDotStayingInsideRoot_Translates()
    {
        // Net sonuç gerçekten kök altındaysa (ör. "foo/../bar" == "bar"), engellenmemeli.
        var (ok, resolved, _) = HostPathResolver.Resolve("C:/PROJECTS", @"C:\PROJECTS\foo\..\..\PROJECTS\bar");

        Assert.True(ok);
        Assert.Equal("/host-projects/bar", resolved);
    }
}
