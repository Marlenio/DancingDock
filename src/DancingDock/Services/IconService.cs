using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DancingDock.Interop;
using DancingDock.Models;

namespace DancingDock.Services;

/// <summary>
/// Extracts icons from the Windows Shell (highest available resolution),
/// supports user-supplied icon overrides and caches results in memory and on
/// disk to avoid repeated filesystem/shell access.
/// </summary>
public class IconService : IDisposable
{
    /// <summary>
    /// Bumped whenever the icon extraction pipeline changes so stale cached
    /// bitmaps are regenerated instead of being served forever. Version 2
    /// switched from SHGetFileInfo (32px) to IShellItemImageFactory plus .lnk
    /// target resolution; version 3 guarantees a >=256px extraction source.
    /// </summary>
    public const int CacheVersion = 3;

    private readonly ConcurrentDictionary<string, BitmapSource> _memoryCache = new();
    private readonly object _memoryCacheLock = new();
    private readonly Dictionary<string, long> _memoryCacheLastUsed = new();
    private readonly Dictionary<string, long> _memoryCacheEntryBytes = new();
    private long _memoryCacheBytes;
    private long _memoryCacheClock;
    private const int MaxMemoryCacheEntries = 128;
    private const long MaxMemoryCacheBytes = 64L * 1024 * 1024;
    // Exact keys are tracked per item so invalidation does not have to guess
    // which timestamp/size/arrow variant was cached.
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _itemCacheKeys = new();
    private readonly string _cacheDirectory;

    /// <summary>Raised after an item's icon entries are invalidated.</summary>
    public event Action<DockItem>? ItemInvalidated;

    /// <summary>
    /// When false, the shortcut-arrow overlay is not requested from the shell
    /// (spec §9: option to show/hide the link identification arrow). The flag
    /// is part of the cache key, so toggling it regenerates the affected icons.
    /// </summary>
    public bool ShowShortcutArrows { get; set; } = true;

    public IconService(string cacheDirectory)
    {
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(cacheDirectory);
        SweepStaleCacheFiles();
        PruneDiskCache();
    }

    // The disk cache holds one PNG per item per rendered size (the icon size
    // slider generates a new key per size), so it grows slowly forever. Keep
    // it bounded: delete files not rewritten for 30 days, then the oldest
    // ones until at most MaxDiskCacheFiles remain. Deleted entries are simply
    // regenerated on next use.
    private const int MaxDiskCacheFiles = 400;
    private const int DiskCacheMaxAgeDays = 30;

    private void PruneDiskCache()
    {
        try
        {
            var survivors = new List<(string Path, DateTime Written)>();
            foreach (var file in Directory.GetFiles(_cacheDirectory, "*.png"))
            {
                try
                {
                    var written = File.GetLastWriteTimeUtc(file);
                    if (written < DateTime.UtcNow.AddDays(-DiskCacheMaxAgeDays))
                    {
                        try { File.Delete(file); }
                        catch (Exception ex) { Logger.Debug($"Icon cache prune failed for {file}: {ex.Message}"); }
                    }
                    else survivors.Add((file, written));
                }
                catch { /* ignore */ }
            }

            if (survivors.Count > MaxDiskCacheFiles)
            {
                survivors.Sort((a, b) => a.Written.CompareTo(b.Written)); // oldest first
                int excess = survivors.Count - MaxDiskCacheFiles;
                for (int i = 0; i < excess; i++)
                {
                    try { File.Delete(survivors[i].Path); }
                    catch { /* ignore */ }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Debug($"Icon cache prune failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes cache files written by older pipeline versions so every icon is
    /// re-extracted at the current (high) resolution on first use.
    /// </summary>
    private void SweepStaleCacheFiles()
    {
        string prefix = $"v{CacheVersion}_";
        try
        {
            foreach (var file in Directory.GetFiles(_cacheDirectory, "*.png"))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    try { File.Delete(file); }
                    catch (Exception ex) { Logger.Debug($"Icon cache sweep failed for {name}: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Debug($"Icon cache sweep skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the icon for a dock item synchronously (memory/disk cache first).
    /// </summary>
    public BitmapSource? GetIcon(DockItem item, double sizeDip)
    {
        int sizePx = (int)Math.Ceiling(sizeDip * 2); // render at 2x for crisp scaling
        string cacheKey = BuildCacheKey(item, sizePx, ShowShortcutArrows);
        TrackCacheKey(item.Id, cacheKey);

        if (TryGetMemoryIcon(cacheKey, out var cached))
            return cached;

        BitmapSource? fromDisk = LoadFromDiskCache(cacheKey);
        if (fromDisk != null)
        {
            CacheMemoryIcon(cacheKey, fromDisk);
            return fromDisk;
        }

        BitmapSource? icon = ExtractIcon(item, sizePx);
        if (icon != null)
        {
            CacheMemoryIcon(cacheKey, icon);
            SaveToDiskCache(cacheKey, icon);
        }
        return icon;
    }

    /// <summary>Asynchronous variant for UI-thread friendly loading.</summary>
    public async Task<BitmapSource?> GetIconAsync(DockItem item, double sizeDip)
    {
        return await Task.Run(() => GetIcon(item, sizeDip));
    }

    public static string BuildCacheKey(DockItem item, int sizePx) => BuildCacheKey(item, sizePx, true);

    public static string BuildCacheKey(DockItem item, int sizePx, bool showShortcutArrows)
    {
        string shellTimestamp = GetPathTimestamp(item.Target);
        string source = !string.IsNullOrEmpty(item.CustomIconPath) && File.Exists(item.CustomIconPath)
            ? "custom:" + item.CustomIconPath + ":" + GetPathTimestamp(item.CustomIconPath) +
              "|shell:" + item.Target + ":" + shellTimestamp
            : "shell:" + item.Target + ":" + shellTimestamp;
        // The shortcut-arrow option changes the rendered icon, so it must be part
        // of the cache identity (spec §9).
        if (!showShortcutArrows) source += "|noarrow";
        string hash = Sha1(source);
        return $"v{CacheVersion}_{hash}_{sizePx}.png";
    }

    private static string GetPathTimestamp(string path)
    {
        try
        {
            if (File.Exists(path)) return File.GetLastWriteTimeUtc(path).Ticks.ToString();
            if (Directory.Exists(path)) return Directory.GetLastWriteTimeUtc(path).Ticks.ToString();
        }
        catch (Exception ex)
        {
            Logger.Debug($"Icon timestamp unavailable for '{path}': {ex.Message}");
        }
        return string.Empty;
    }

    private static string Sha1(string value)
    {
        byte[] bytes = SHA1.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private void TrackCacheKey(Guid itemId, string key)
    {
        var keys = _itemCacheKeys.GetOrAdd(itemId, _ => new ConcurrentDictionary<string, byte>());
        keys.TryAdd(key, 0);
    }

    private static long EstimateMemoryBytes(BitmapSource image)
    {
        long bytesPerPixel = Math.Max(1, image.Format.BitsPerPixel / 8);
        return (long)image.PixelWidth * image.PixelHeight * bytesPerPixel;
    }

    private bool TryGetMemoryIcon(string key, out BitmapSource? image)
    {
        lock (_memoryCacheLock)
        {
            if (!_memoryCache.TryGetValue(key, out image)) return false;
            if (_memoryCacheLastUsed.ContainsKey(key))
                _memoryCacheLastUsed[key] = ++_memoryCacheClock;
            return true;
        }
    }

    private void CacheMemoryIcon(string key, BitmapSource image)
    {
        long entryBytes = EstimateMemoryBytes(image);
        if (entryBytes > MaxMemoryCacheBytes) return;

        lock (_memoryCacheLock)
        {
            if (_memoryCache.TryGetValue(key, out var previous))
            {
                _memoryCacheBytes -= _memoryCacheEntryBytes.TryGetValue(key, out long oldBytes)
                    ? oldBytes
                    : EstimateMemoryBytes(previous);
            }
            _memoryCache[key] = image;
            _memoryCacheEntryBytes[key] = entryBytes;
            _memoryCacheLastUsed[key] = ++_memoryCacheClock;
            _memoryCacheBytes += entryBytes;

            while (_memoryCache.Count > MaxMemoryCacheEntries || _memoryCacheBytes > MaxMemoryCacheBytes)
            {
                string? oldest = _memoryCacheLastUsed
                    .OrderBy(pair => pair.Value)
                    .Select(pair => pair.Key)
                    .FirstOrDefault();
                if (oldest == null) break;
                if (_memoryCache.TryRemove(oldest, out var removed))
                {
                    _memoryCacheBytes -= _memoryCacheEntryBytes.TryGetValue(oldest, out long bytes)
                        ? bytes
                        : EstimateMemoryBytes(removed);
                }
                _memoryCacheEntryBytes.Remove(oldest);
                _memoryCacheLastUsed.Remove(oldest);
            }
        }
    }

    private void RemoveMemoryCacheEntry(string key)
    {
        lock (_memoryCacheLock)
        {
            if (_memoryCache.TryRemove(key, out var removed))
            {
                _memoryCacheBytes -= _memoryCacheEntryBytes.TryGetValue(key, out long bytes)
                    ? bytes
                    : EstimateMemoryBytes(removed);
            }
            _memoryCacheEntryBytes.Remove(key);
            _memoryCacheLastUsed.Remove(key);
        }
    }

    private void ClearMemoryCache()
    {
        lock (_memoryCacheLock)
        {
            _memoryCache.Clear();
            _memoryCacheLastUsed.Clear();
            _memoryCacheEntryBytes.Clear();
            _memoryCacheBytes = 0;
        }
    }

    private BitmapSource? ExtractIcon(DockItem item, int sizePx)
    {
        // 1) Custom icon override
        if (!string.IsNullOrEmpty(item.CustomIconPath) && File.Exists(item.CustomIconPath))
        {
            BitmapSource? custom = TryLoadCustomIcon(item.CustomIconPath);
            if (custom != null) return custom;
            Logger.Warn($"Custom icon could not be loaded: {item.CustomIconPath}");
        }

        // 2) Shell icon
        return GetShellIcon(item.Target, sizePx, ShowShortcutArrows);
    }

    private static BitmapSource? TryLoadCustomIcon(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();

        // WPF natively supports ICO/PNG/JPEG/BMP/TIFF/GIF. WEBP and SVG are not
        // supported by the WPF imaging stack; we attempt them anyway and fall
        // back to the shell icon when decoding fails (documented limitation).
        try
        {
            var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch (Exception ex)
        {
            Logger.Debug($"Custom icon decode failed for {path} ({ext}): {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Resolves a .lnk shortcut to its real target so dock icons match the
    /// application the shortcut points at (not the generic shortcut icon).
    /// Chained shortcuts are followed up to a small depth limit; any failure
    /// (missing file, COM error, broken link) returns the input unchanged.
    /// </summary>
    public static string ResolveShortcutTarget(string path, int depth = 0)
    {
        if (depth > 3 || string.IsNullOrEmpty(path))
            return path;
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return path;

        // The running-app scan resolves the same .lnk targets on every cycle
        // and COM resolution is not free: cache the resolved targets. The
        // cache is cleared wholesale when it reaches the limit, and per item
        // on icon invalidation (see InvalidateItem).
        if (_shortcutTargetCache.TryGetValue(path, out string? cached))
            return cached;

        string resolved = ResolveShortcutTargetUncached(path, depth);
        if (_shortcutTargetCache.Count >= ShortcutCacheLimit)
            _shortcutTargetCache.Clear();
        _shortcutTargetCache[path] = resolved;
        return resolved;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string>
        _shortcutTargetCache = new(StringComparer.OrdinalIgnoreCase);
    private const int ShortcutCacheLimit = 512;

    private static string ResolveShortcutTargetUncached(string path, int depth)
    {
        try
        {
            Type? linkType = Type.GetTypeFromCLSID(NativeMethods.CLSID_ShellLink);
            if (linkType == null) return path;

            var link = (NativeMethods.IShellLinkW)Activator.CreateInstance(linkType)!;
            try
            {
                var persist = (NativeMethods.IPersistFile)link;
                if (persist.Load(path, NativeMethods.STGM_READ) != 0)
                    return path;

                var buffer = new StringBuilder(1024);
                if (link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, NativeMethods.SLGP_UNCPRIORITY) != 0)
                    return path;

                string target = buffer.ToString();
                if (string.IsNullOrEmpty(target))
                    return path;

                Logger.Debug($"Resolved shortcut {path} -> {target}");
                return ResolveShortcutTarget(target, depth + 1);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug($"Shortcut resolution failed for {path}: {ex.Message}");
            return path;
        }
    }

    /// <summary>
    /// Minimum extraction size requested from the shell image factory. The
    /// factory returns an image at (at least) the requested size, so asking
    /// for >= 256px guarantees a crisp source for any dock icon size, even
    /// when heavily magnified.
    /// </summary>
    private const int MinFactoryExtractSize = 256;

    /// <summary>
    /// High-resolution extraction via IShellItemImageFactory: returns a
    /// 256px+ bitmap instead of the 32px SHGetFileInfo large icon.
    /// </summary>
    private static BitmapSource? GetShellIconHighRes(string path, int sizePx)
    {
        NativeMethods.IShellItemImageFactory? factory = null;
        IntPtr hbm = IntPtr.Zero;
        try
        {
            Guid iid = typeof(NativeMethods.IShellItemImageFactory).GUID;
            NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            if (factory == null) return null;

            int extractSize = Math.Max(sizePx, MinFactoryExtractSize);
            int hr = factory.GetImage(new NativeMethods.SIZE(extractSize, extractSize), NativeMethods.SHIL_JUMBO, out hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            Logger.Debug($"High-res icon extraction failed for {path}: {ex.Message}");
            return null;
        }
        finally
        {
            try
            {
                if (hbm != IntPtr.Zero) NativeMethods.DeleteObject(hbm);
            }
            finally
            {
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }
    }

    private static BitmapSource? GetShellIcon(string path, int sizePx, bool showArrows)
    {
        // Shortcut-arrow option (spec §9): when enabled, a .lnk is extracted
        // from the link itself so the shell renders the target icon together
        // with the identification arrow overlay. When disabled (or extraction
        // fails) the link is resolved to its real target instead.
        bool isLnk = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        if (showArrows && isLnk && File.Exists(path))
        {
            BitmapSource? withArrow = GetShellIconHighRes(path, sizePx);
            if (withArrow != null) return withArrow;
        }

        // Resolve .lnk shortcuts to their real target first.
        string resolved = ResolveShortcutTarget(path);

        // Prefer the high-resolution shell image factory for real files/folders.
        if (File.Exists(resolved) || Directory.Exists(resolved))
        {
            BitmapSource? highRes = GetShellIconHighRes(resolved, sizePx);
            if (highRes != null) return highRes;
        }

        // Fallback: SHGetFileInfo (also covers URLs and non-file targets).
        return GetShellIconLegacy(resolved, sizePx, showArrows);
    }

    private static BitmapSource? GetShellIconLegacy(string path, int sizePx, bool showArrows)
    {
        try
        {
            // For URLs and non-file targets, use the file-attribute fallback so
            // the shell returns a generic icon of the right type.
            bool isFile = File.Exists(path) || Directory.Exists(path);
            uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
            if (showArrows) flags |= NativeMethods.SHGFI_ADDOVERLAYS;
            if (!isFile)
            {
                flags |= NativeMethods.SHGFI_USEFILEATTRIBUTES;
                if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    path = "http://generic.png";
            }

            var info = new NativeMethods.SHFILEINFO();
            IntPtr result = NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), flags);
            if (info.hIcon == IntPtr.Zero)
                return null;

            try
            {
                if (result == IntPtr.Zero) return null;
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(sizePx, sizePx));
                source.Freeze();
                return source;
            }
            finally
            {
                NativeMethods.DestroyIcon(info.hIcon);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Shell icon extraction failed for '{path}': {ex.Message}");
            return null;
        }
    }

    private BitmapSource? LoadFromDiskCache(string key)
    {
        try
        {
            string path = Path.Combine(_cacheDirectory, key);
            if (!File.Exists(path)) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private void SaveToDiskCache(string key, BitmapSource source)
    {
        try
        {
            string path = Path.Combine(_cacheDirectory, key);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        catch (Exception ex)
        {
            Logger.Debug($"Icon disk cache write failed: {ex.Message}");
        }
    }

    public void InvalidateItem(DockItem item)
    {
        // A re-pointed .lnk must resolve afresh after invalidation. The scan
        // caches under the expanded target path (see RunningAppService.Matches).
        if (!string.IsNullOrEmpty(item.Target))
            _shortcutTargetCache.TryRemove(AppLauncher.ExpandPath(item.Target), out _);

        if (_itemCacheKeys.TryGetValue(item.Id, out var keys))
        {
            foreach (var key in keys.Keys.ToList())
            {
                RemoveMemoryCacheEntry(key);
                keys.TryRemove(key, out _);
                try
                {
                    string path = Path.Combine(_cacheDirectory, key);
                    if (File.Exists(path)) File.Delete(path);
                }
                catch { /* ignore */ }
            }
            _itemCacheKeys.TryRemove(item.Id, out _);
        }

        // WidgetVisual owns a separate custom-icon/reflection cache in
        // Widgets/Widgets.cs. Subscribers can clear that cache for this item.
        try { ItemInvalidated?.Invoke(item); }
        catch (Exception ex) { Logger.Error("Item icon invalidation handler failed", ex); }
    }

    public void ClearCache()
    {
        ClearMemoryCache();
        _itemCacheKeys.Clear();
        _shortcutTargetCache.Clear();
        try
        {
            foreach (var file in Directory.GetFiles(_cacheDirectory, "*.png"))
                File.Delete(file);
        }
        catch (Exception ex)
        {
            Logger.Debug($"Icon cache clear failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        ClearMemoryCache();
        _itemCacheKeys.Clear();
    }
}
