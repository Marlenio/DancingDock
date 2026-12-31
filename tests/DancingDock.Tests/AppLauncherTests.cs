using DancingDock.Models;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for target classification and path expansion (pure logic).
/// </summary>
public class AppLauncherTests
{
    [Theory]
    [InlineData("https://example.com", DockItemType.Url)]
    [InlineData("http://example.com", DockItemType.Url)]
    [InlineData("www.example.com", DockItemType.Url)]
    [InlineData("HTTPS://EXAMPLE.COM", DockItemType.Url)]
    public void ClassifyTarget_Urls(string target, DockItemType expected)
    {
        Assert.Equal(expected, AppLauncher.ClassifyTarget(target));
    }

    [Theory]
    [InlineData(@"C:\Program Files\App\app.exe", DockItemType.Application)]
    [InlineData(@"C:\Users\me\Desktop\shortcut.lnk", DockItemType.Application)]
    [InlineData(@"D:\TOOLS\TOOL.EXE", DockItemType.Application)]
    public void ClassifyTarget_Applications(string target, DockItemType expected)
    {
        Assert.Equal(expected, AppLauncher.ClassifyTarget(target));
    }

    [Theory]
    [InlineData(@"C:\scripts\build.bat", DockItemType.Script)]
    [InlineData(@"C:\scripts\build.cmd", DockItemType.Script)]
    [InlineData(@"C:\scripts\build.ps1", DockItemType.Script)]
    public void ClassifyTarget_Scripts(string target, DockItemType expected)
    {
        Assert.Equal(expected, AppLauncher.ClassifyTarget(target));
    }

    [Theory]
    [InlineData(@"C:\docs\notes.txt", DockItemType.Document)]
    [InlineData(@"C:\docs\report.pdf", DockItemType.Document)]
    [InlineData(@"", DockItemType.Document)]
    [InlineData("   ", DockItemType.Document)]
    public void ClassifyTarget_Documents(string target, DockItemType expected)
    {
        Assert.Equal(expected, AppLauncher.ClassifyTarget(target));
    }

    [Fact]
    public void ExpandPath_ExpandsEnvironmentVariables()
    {
        string expanded = AppLauncher.ExpandPath(@"%SystemRoot%\notepad.exe");
        Assert.DoesNotContain("%", expanded);
        Assert.True(System.IO.Path.IsPathRooted(expanded));
    }

    [Fact]
    public void ExpandPath_LeavesPlainPathUntouched()
    {
        Assert.Equal(@"C:\plain\path.exe", AppLauncher.ExpandPath(@"C:\plain\path.exe"));
    }

    [Fact]
    public void ExpandPath_HandlesNullAndEmpty()
    {
        Assert.Equal("", AppLauncher.ExpandPath(""));
        Assert.Null(AppLauncher.ExpandPath(null!));
    }

    [Fact]
    public void Launch_MissingExecutable_ReturnsFalse()
    {
        var item = new DockItem
        {
            Name = "Missing",
            Target = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                Guid.NewGuid().ToString("N"), "missing.exe")
        };

        Assert.False(AppLauncher.Launch(item));
    }
}