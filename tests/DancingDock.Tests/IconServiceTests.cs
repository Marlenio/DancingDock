using System.IO;
using System.Runtime.InteropServices;
using DancingDock.Interop;
using DancingDock.Models;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the high-resolution icon pipeline (Section 9): versioned cache
/// keys, stale-cache sweeping, .lnk target resolution and shell icon
/// extraction at jumbo resolution.
/// </summary>
public class IconServiceTests : IDisposable
{
    private readonly string _tempDir;

    public IconServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "DancingDockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { /* best effort */ }
    }

    [Fact]
    public void BuildCacheKey_UsesCurrentVersionPrefix()
    {
        var item = new DockItem { Target = @"C:\Windows\System32\notepad.exe" };
        string key = IconService.BuildCacheKey(item, 120);

        Assert.StartsWith($"v{IconService.CacheVersion}_", key);
        Assert.EndsWith("_120.png", key);
    }

    [Fact]
    public void Constructor_SweepsStaleCacheFiles()
    {
        File.WriteAllText(Path.Combine(_tempDir, "v1_abc_120.png"), "old pipeline");
        File.WriteAllText(Path.Combine(_tempDir, "legacy_abc_120.png"), "pre-versioning");
        File.WriteAllText(Path.Combine(_tempDir, $"v{IconService.CacheVersion}_keep_120.png"), "current");
        File.WriteAllText(Path.Combine(_tempDir, "notes.txt"), "not an icon");

        using var service = new IconService(_tempDir);

        Assert.False(File.Exists(Path.Combine(_tempDir, "v1_abc_120.png")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "legacy_abc_120.png")));
        Assert.True(File.Exists(Path.Combine(_tempDir, $"v{IconService.CacheVersion}_keep_120.png")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "notes.txt"))); // only *.png is swept
    }

    [Fact]
    public void ResolveShortcutTarget_NonLnkPath_ReturnsInput()
    {
        Assert.Equal(@"C:\Windows\System32\notepad.exe",
            IconService.ResolveShortcutTarget(@"C:\Windows\System32\notepad.exe"));
    }

    [Fact]
    public void ResolveShortcutTarget_MissingLnk_ReturnsInput()
    {
        string missing = Path.Combine(_tempDir, "does_not_exist.lnk");
        Assert.Equal(missing, IconService.ResolveShortcutTarget(missing));
    }

    [Fact]
    public void ResolveShortcutTarget_RealLnk_ResolvesToTarget()
    {
        string target = Path.Combine(_tempDir, "target.txt");
        File.WriteAllText(target, "x");
        string lnk = Path.Combine(_tempDir, "shortcut.lnk");
        CreateShortcut(lnk, target);

        string resolved = IconService.ResolveShortcutTarget(lnk);

        Assert.Equal(target, resolved);
    }

    [Fact]
    public void GetIcon_RealExecutable_ReturnsHighResolutionBitmap()
    {
        using var service = new IconService(_tempDir);
        var item = new DockItem { Target = @"C:\Windows\System32\notepad.exe" };

        var icon = service.GetIcon(item, 64); // displays at 128px, but the
                                              // factory path guarantees >=256px

        Assert.NotNull(icon);
        Assert.True(icon!.PixelWidth >= 256, $"expected >=256px, got {icon.PixelWidth}");
    }

    /// <summary>Creates a real .lnk file via IShellLinkW + IPersistFile.</summary>
    private static void CreateShortcut(string lnkPath, string targetPath)
    {
        Type? linkType = Type.GetTypeFromCLSID(NativeMethods.CLSID_ShellLink);
        Assert.NotNull(linkType);

        var link = (NativeMethods.IShellLinkW)Activator.CreateInstance(linkType!)!;
        try
        {
            link.SetPath(targetPath);
            var persist = (NativeMethods.IPersistFile)link;
            Assert.Equal(0, persist.Save(lnkPath, true));
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }
}