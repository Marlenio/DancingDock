using System.Reflection;
using DancingDock.Models;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests the pure running-app matching rules without enumerating native windows.
/// </summary>
public class RunningAppServiceTests
{
    private static bool Matches(DockItem item, RunningAppService.WindowEntry entry)
    {
        // Matches is pure for these .exe entries and does not call native APIs.
        // The application source is intentionally unchanged, so invoke that
        // private pure helper rather than performing a real window scan.
        var method = typeof(RunningAppService).GetMethod(
            "Matches", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return (bool)method!.Invoke(null, new object[] { item, entry })!;
    }

    private static RunningAppService.WindowEntry Entry(string path, string aumid) =>
        new(new IntPtr(1), 42, "App", path, aumid);

    [Fact]
    public void Matches_AumidMatch_DoesNotRequirePathMatch()
    {
        var item = new DockItem { Target = @"C:\Apps\Other.exe", AppUserModelId = "same" };

        Assert.True(Matches(item, Entry(@"C:\Apps\App.exe", "same")));
    }

    [Fact]
    public void Matches_AumidMismatch_DoesNotFallBackToPath()
    {
        var item = new DockItem { Target = @"C:\Apps\App.exe", AppUserModelId = "item" };

        Assert.False(Matches(item, Entry(@"C:\Apps\App.exe", "different")));
    }

    [Fact]
    public void Matches_PathFallback_WhenItemAumidIsMissing()
    {
        var item = new DockItem { Target = @"C:\Apps\App.exe", AppUserModelId = "" };

        Assert.True(Matches(item, Entry(@"C:\Apps\App.exe", "window")));
    }
}
