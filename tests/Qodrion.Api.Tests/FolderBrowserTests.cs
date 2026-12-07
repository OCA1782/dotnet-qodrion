using Qodrion.Api.Scans;
using Xunit;

namespace Qodrion.Api.Tests;

public class FolderBrowserTests : IDisposable
{
    private readonly DirectoryInfo _mount = Directory.CreateTempSubdirectory("qodrion-browse-");
    private readonly DirectoryInfo _mount2 = Directory.CreateTempSubdirectory("qodrion-browse2-");

    private static readonly ScanRoot Root1 = new("D:/Work/Test", "/host-projects");
    private static readonly ScanRoot Root2 = new("E:/Other", "/host-projects-2");

    public FolderBrowserTests()
    {
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "Alpha"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "beta", "Inner"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "node_modules"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, ".git"));
        File.WriteAllText(Path.Combine(_mount.FullName, "Alpha", "App.csproj"), "<Project/>");
        Directory.CreateDirectory(Path.Combine(_mount2.FullName, "Gamma"));
    }

    public void Dispose()
    {
        _mount.Delete(recursive: true);
        _mount2.Delete(recursive: true);
    }

    private string Physical(ScanRoot root) => root.MountPoint == Root1.MountPoint ? _mount.FullName : _mount2.FullName;

    [Fact]
    public void SingleRoot_ListsFoldersSorted_HidesNoise_AndMarksProjects_WithWindowsHostPaths()
    {
        var (ok, listing, _) = FolderBrowser.Browse([Root1], null, Physical);

        Assert.True(ok);
        Assert.Equal(@"D:\Work\Test", listing!.Current);
        Assert.Null(listing.Parent);
        Assert.False(listing.IsRootList);
        Assert.Equal(["Alpha", "beta"], listing.Directories.Select(d => d.Name));
        Assert.Equal(@"D:\Work\Test\Alpha", listing.Directories[0].Path);
        Assert.True(listing.Directories[0].LooksLikeProject);
        Assert.False(listing.Directories[1].LooksLikeProject);
    }

    [Fact]
    public void Subfolder_HasParent_AndAcceptsForwardOrBackSlashes()
    {
        var (ok, listing, _) = FolderBrowser.Browse([Root1], @"d:\work\test\beta", Physical);

        Assert.True(ok);
        Assert.Equal(@"D:\Work\Test\beta", listing!.Current);
        Assert.Equal(@"D:\Work\Test", listing.Parent);
        Assert.Equal(["Inner"], listing.Directories.Select(d => d.Name));
        Assert.Equal(@"D:\Work\Test\beta\Inner", listing.Directories[0].Path);
    }

    [Fact]
    public void MultipleRoots_TopLevelListsTheRoots_AndRootParentPointsBackToTheList()
    {
        var top = FolderBrowser.Browse([Root1, Root2], null, Physical);

        Assert.True(top.Ok);
        Assert.True(top.Listing!.IsRootList);
        Assert.Equal([@"D:\Work\Test", @"E:\Other"], top.Listing.Directories.Select(d => d.Path));

        var inRoot2 = FolderBrowser.Browse([Root1, Root2], @"E:\Other", Physical);
        Assert.Equal(["Gamma"], inRoot2.Listing!.Directories.Select(d => d.Name));
        Assert.Equal(string.Empty, inRoot2.Listing.Parent);

        var deeper = FolderBrowser.Browse([Root1, Root2], @"E:\Other\Gamma", Physical);
        Assert.Equal(@"E:\Other", deeper.Listing!.Parent);
    }

    [Theory]
    [InlineData("D:/Work/TestFoo")]
    [InlineData("D:/Work/Test/../Other")]
    [InlineData("C:/Windows")]
    [InlineData("E:/OtherFoo")]
    public void OutsideAllRoots_IsRejected(string path)
    {
        var (ok, listing, error) = FolderBrowser.Browse([Root1, Root2], path, Physical);

        Assert.False(ok);
        Assert.Null(listing);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void MissingFolder_IsRejected()
    {
        var (ok, _, error) = FolderBrowser.Browse([Root1], @"D:\Work\Test\yok", Physical);

        Assert.False(ok);
        Assert.Contains("bulunamad", error);
    }

    [Fact]
    public void NoScanRoot_ReturnsClearError()
    {
        var (ok, _, error) = FolderBrowser.Browse([], null, Physical);

        Assert.False(ok);
        Assert.Contains("QODRION_SCAN_ROOT", error);
    }

    [Fact]
    public void DriveRoot_IsShownWithTrailingBackslash_AlsoAsParent()
    {
        var drive = new ScanRoot("D:/", "/host-projects");

        var root = FolderBrowser.Browse([drive], null, _ => _mount.FullName);
        Assert.Equal(@"D:\", root.Listing!.Current);
        Assert.Equal(@"D:\Alpha", root.Listing.Directories[0].Path);

        var sub = FolderBrowser.Browse([drive], @"D:\beta", _ => _mount.FullName);
        Assert.Equal(@"D:\", sub.Listing!.Parent);
        Assert.Equal(@"D:\beta\Inner", sub.Listing.Directories[0].Path);
    }

    [Fact]
    public void Options_Roots_SkipsEmpty_AndNumbersMountPoints()
    {
        var options = new ScanPathOptions { HostRoot = "D:/A", HostRoot3 = "F:/C" };

        Assert.Equal(
            [new ScanRoot("D:/A", "/host-projects"), new ScanRoot("F:/C", "/host-projects-3")],
            options.Roots());
    }

    [Fact]
    public void Resolver_MapsEachRootToItsOwnMountPoint()
    {
        var roots = new[] { Root1, Root2 };

        Assert.Equal("/host-projects/a", HostPathResolver.ResolveInRoots(roots, @"D:\Work\Test\a").ResolvedPath);
        Assert.Equal("/host-projects-2/Gamma", HostPathResolver.ResolveInRoots(roots, @"e:\other\Gamma").ResolvedPath);
        Assert.Equal("/host-projects-2", HostPathResolver.ResolveInRoots(roots, "/host-projects-2").ResolvedPath);
        Assert.False(HostPathResolver.ResolveInRoots(roots, @"C:\x").Ok);
        Assert.False(HostPathResolver.ResolveInRoots(roots, "/host-projects-2/../etc").Ok);
    }
}
