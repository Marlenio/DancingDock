using System.Linq;
using System.Reflection;
using System.Threading;
using DancingDock.Interop;
using DancingDock.Models;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests the pure running-app matching rules without enumerating native
/// windows, plus one integration test that scans a real minimized window.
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

    // ------------------------------------------------------------------
    // Integration: a real minimized window must stay in the scan (DD-01).
    // ------------------------------------------------------------------

    [Fact]
    public void Scan_MinimizedWindow_RemainsRunning_AndBringToFrontRestoresIt()
    {
        var (normalCount, minimizedCount, iconicAfterBringToFront) = RunOnStaThread(() =>
        {
            string title = "DancingDockTests_MinimizeProbe_" + Guid.NewGuid().ToString("N");
            var window = new System.Windows.Window
            {
                Title = title,
                Width = 240,
                Height = 120,
                ShowInTaskbar = true,
                WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
            };
            window.Show();
            window.UpdateLayout();
            Thread.Sleep(400); // let the window finish its first render pass

            var service = new RunningAppService();
            var item = new DockItem
            {
                Name = "Probe",
                Target = Environment.ProcessPath ?? string.Empty,
                Kind = DockItemType.Application,
            };
            service.SetItems(new[] { item });

            service.Scan();
            int normal = service.LastScan.Count(e => e.Title == title);

            window.WindowState = System.Windows.WindowState.Minimized;
            Thread.Sleep(400);
            service.Scan();
            int minimized = service.LastScan.Count(e => e.Title == title);

            // BringToFront must restore the minimized window. The return value
            // is not asserted: SetForegroundWindow can be refused by the
            // foreground lock in a test host, but the restore itself must
            // happen (that is what stops the click from launching a second
            // instance).
            service.BringToFront(item);
            Thread.Sleep(400);
            var helper = new System.Windows.Interop.WindowInteropHelper(window);
            bool iconicAfter = NativeMethods.IsIconic(helper.Handle);

            service.Dispose();
            window.Close();
            return (normal, minimized, iconicAfter);
        });

        Assert.Equal(1, normalCount);
        Assert.Equal(1, minimizedCount);          // minimized windows stay in the scan
        Assert.False(iconicAfterBringToFront);     // BringToFront restored the window
    }

    private static T RunOnStaThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "STA test thread timed out");
        if (error != null) throw error;
        return result;
    }
}
