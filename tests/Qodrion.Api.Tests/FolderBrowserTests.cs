using Qodrion.Api.Scans;
using Xunit;

namespace Qodrion.Api.Tests;

public class FolderBrowserTests : IDisposable
{
    private readonly DirectoryInfo _mount = Directory.CreateTempSubdirectory("qodrion-browse-");

    public FolderBrowserTests()
    {
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "Alpha"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "beta", "Inner"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, "node_modules"));
        Directory.CreateDirectory(Path.Combine(_mount.FullName, ".git"));
        File.WriteAllText(Path.Combine(_mount.FullName, "Alpha", "App.csproj"), "<Project/>");
    }

    public void Dispose() => _mount.Delete(recursive: true);

    [Fact]
    public void Root_ListsFoldersSorted_HidesNoise_AndMarksProjects_WithWindowsHostPaths()
    {
        var (ok, listing, _) = FolderBrowser.Browse("D:/Work/Test", null, _mount.FullName);

        Assert.True(ok);
        Assert.Equal(@"D:\Work\Test", listing!.Root);
        Assert.Null(listing.Parent);
        Assert.Equal(["Alpha", "beta"], listing.Directories.Select(d => d.Name));
        Assert.Equal(@"D:\Work\Test\Alpha", listing.Directories[0].Path);
        Assert.True(listing.Directories[0].LooksLikeProject);
        Assert.False(listing.Directories[1].LooksLikeProject);
    }

    [Fact]
    public void Subfolder_HasParent_AndAcceptsForwardOrBackSlashes()
    {
        var (ok, listing, _) = FolderBrowser.Browse("D:/Work/Test", @"d:\work\test\beta", _mount.FullName);

        Assert.True(ok);
        Assert.Equal(@"D:\Work\Test\beta", listing!.Current);
        Assert.Equal(@"D:\Work\Test", listing.Parent);
        Assert.Equal(["Inner"], listing.Directories.Select(d => d.Name));
        Assert.Equal(@"D:\Work\Test\beta\Inner", listing.Directories[0].Path);
    }

    [Theory]
    [InlineData("D:/Work/TestFoo")]
    [InlineData("D:/Work/Test/../Other")]
    [InlineData("C:/Windows")]
    public void OutsideRoot_IsRejected(string path)
    {
        var (ok, listing, error) = FolderBrowser.Browse("D:/Work/Test", path, _mount.FullName);

        Assert.False(ok);
        Assert.Null(listing);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void MissingFolder_IsRejected()
    {
        var (ok, _, error) = FolderBrowser.Browse("D:/Work/Test", @"D:\Work\Test\yok", _mount.FullName);

        Assert.False(ok);
        Assert.Contains("bulunamad", error);
    }

    [Fact]
    public void NoScanRoot_ReturnsClearError()
    {
        var (ok, _, error) = FolderBrowser.Browse(null, null, _mount.FullName);

        Assert.False(ok);
        Assert.Contains("QODRION_SCAN_ROOT", error);
    }
}
