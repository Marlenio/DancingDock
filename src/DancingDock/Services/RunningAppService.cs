using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DancingDock.Interop;
using DancingDock.Models;

namespace DancingDock.Services;

public record RunningAppInfo(bool IsRunning, int WindowCount, IntPtr FirstWindowHandle);

/// <summary>
/// Monitors open windows and matches them against dock items using the
/// executable path and, when available, the AppUserModelID. Uses a low
/// frequency timer (event-driven where possible) to keep CPU usage low.
/// </summary>
public class RunningAppService : IDisposable
{
    private readonly ConcurrentDictionary<uint, string> _pidPathCache = new();
    private readonly ConcurrentDictionary<uint, string> _pidAumidCache = new();
    private System.Windows.Threading.DispatcherTimer? _timer;
    private List<WindowEntry> _lastScan = new();

    public record WindowEntry(IntPtr Handle, uint Pid, string Title, string ProcessPath, string AppUserModelId);

    /// <summary>Raised on the UI thread after each scan with per-item state.</summary>
    public event Action<Dictionary<Guid, RunningAppInfo>>? RunningChanged;

    /// <summary>Raised with windows that are not represented on the dock.</summary>
    public event Action<IReadOnlyList<WindowEntry>>? NonDockedWindowsChanged;

    public IReadOnlyList<WindowEntry> LastScan => _lastScan;

    public void Start(int intervalMs)
    {
        Stop();
        _timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(500, intervalMs))
        };
        _timer.Tick += (_, _) => Scan();
        _timer.Start();
        Scan();
    }

    public void Stop()
    {
        if (_timer != null)
        {
            _timer.Stop();
            _timer = null;
        }
    }

    public void Scan()
    {
        try
        {
            // Windows reuses PIDs: a path cached for a process that has since
            // exited would be matched against a brand-new process holding the
            // same PID, producing wrong running state and BringToFront on the
            // wrong window. Rebuild the caches every scan; the window
            // enumeration dominates the cost, so this is not measurable.
            _pidPathCache.Clear();
            _pidAumidCache.Clear();

            var entries = new List<WindowEntry>();

            NativeMethods.EnumWindows((IntPtr hWnd, IntPtr lParam) =>
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(hWnd)) return true;
                    if (NativeMethods.IsIconic(hWnd)) return true;

                    int len = NativeMethods.GetWindowTextLength(hWnd);
                    if (len == 0) return true;

                    var sb = new StringBuilder(len + 1);
                    NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
                    string title = sb.ToString();

                    // Skip tool windows / our own windows
                    long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                    if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

                    NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
                    if (pid == 0) return true;

                    string processPath = GetProcessPath(pid);
                    string aumid = GetAppUserModelId(hWnd);

                    entries.Add(new WindowEntry(hWnd, pid, title, processPath, aumid));
                }
                catch
                {
                    // A single bad window must never break the scan.
                }
                return true;
            }, IntPtr.Zero);

            _lastScan = entries;
            RaiseEvents(entries);
        }
        catch (Exception ex)
        {
            Logger.Error("Window scan failed", ex);
        }
    }

    private IEnumerable<DockItem> _items = Array.Empty<DockItem>();

    public void SetItems(IEnumerable<DockItem> items) => _items = items.ToList();

    private void RaiseEvents(List<WindowEntry> entries)
    {
        var items = _items.Where(i => i.Kind != DockItemType.Separator && i.Kind != DockItemType.Widget).ToList();
        var result = new Dictionary<Guid, RunningAppInfo>();

        foreach (var item in items)
        {
            var matches = entries.Where(e => Matches(item, e)).ToList();
            result[item.Id] = new RunningAppInfo(
                matches.Count > 0,
                matches.Count,
                matches.FirstOrDefault()?.Handle ?? IntPtr.Zero);
        }

        try
        {
            RunningChanged?.Invoke(result);
        }
        catch (Exception ex)
        {
            Logger.Error("RunningChanged handler failed", ex);
        }

        if (_showNonDocked)
        {
            var dockedHandles = new HashSet<IntPtr>(entries.Where(e => items.Any(i => Matches(i, e))).Select(e => e.Handle));
            var nonDocked = entries.Where(e => !dockedHandles.Contains(e.Handle) && !string.IsNullOrEmpty(e.ProcessPath)).ToList();
            try { NonDockedWindowsChanged?.Invoke(nonDocked); } catch { /* ignore */ }
        }
    }

    private bool _showNonDocked;
    public void SetShowNonDocked(bool value) => _showNonDocked = value;

    private static bool Matches(DockItem item, WindowEntry entry)
    {
        if (!string.IsNullOrEmpty(item.AppUserModelId) &&
            !string.IsNullOrEmpty(entry.AppUserModelId) &&
            string.Equals(item.AppUserModelId, entry.AppUserModelId, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrEmpty(item.Target) && !string.IsNullOrEmpty(entry.ProcessPath))
        {
            string target = AppLauncher.ExpandPath(item.Target);
            // A .lnk target (items added from the desktop or Start menu) can never
            // equal the running exe path: resolve the shortcut first so the
            // running indicator and ActivateExisting work for shortcut items too.
            if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string resolved = IconService.ResolveShortcutTarget(target);
                if (!string.IsNullOrWhiteSpace(resolved)) target = resolved;
            }
            return string.Equals(Path.GetFullPath(target), entry.ProcessPath,
                StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private string GetProcessPath(uint pid)
    {
        return _pidPathCache.GetOrAdd(pid, p =>
        {
            try
            {
                using var process = Process.GetProcessById((int)p);
                return process.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                // Access denied or process exited; try native query.
                return GetProcessPathNative(p);
            }
        });
    }

    private static string GetProcessPathNative(uint pid)
    {
        IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return string.Empty;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size))
                return sb.ToString();
            return string.Empty;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private string GetAppUserModelId(IntPtr hWnd)
    {
        NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
        return _pidAumidCache.GetOrAdd(pid, _ => GetAppUserModelIdNative(hWnd));
    }

    private static string GetAppUserModelIdNative(IntPtr hWnd)
    {
        try
        {
            Guid iid = typeof(IPropertyStoreInterop).GUID;
            NativeMethods.SHGetPropertyStoreForWindow(hWnd, ref iid, out object storeObj);
            if (storeObj is not IPropertyStoreInterop store) return string.Empty;

            try
            {
                var key = new NativeMethods.PROPERTYKEY
                {
                    fmtid = NativeMethods.PKEY_AppUserModel_ID,
                    pid = 5
                };
                if (store.GetValue(ref key, out var pv) == 0 && pv.vt == 30 /* VT_LPWSTR */ && pv.pwszVal != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(pv.pwszVal) ?? string.Empty;
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch
        {
            // Property store unavailable on some systems; path matching still works.
        }
        return string.Empty;
    }

    /// <summary>Brings the first window of the item to the foreground.</summary>
    public bool BringToFront(DockItem item)
    {
        Scan();
        var match = _lastScan.FirstOrDefault(e => Matches(item, e));
        if (match == null || match.Handle == IntPtr.Zero) return false;

        if (NativeMethods.IsIconic(match.Handle))
            NativeMethods.ShowWindow(match.Handle, NativeMethods.SW_RESTORE);
        NativeMethods.SetForegroundWindow(match.Handle);
        return true;
    }

    /// <summary>Finds all windows belonging to the item.</summary>
    public List<IntPtr> GetWindows(DockItem item)
    {
        Scan();
        return _lastScan.Where(e => Matches(item, e)).Select(e => e.Handle).ToList();
    }

    public void Dispose()
    {
        Stop();
        _pidPathCache.Clear();
        _pidAumidCache.Clear();
    }
}

[ComImport]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPropertyStoreInterop
{
    [PreserveSig]
    int GetCount(out uint count);
    [PreserveSig]
    int GetAt(uint i, out NativeMethods.PROPERTYKEY pkey);
    [PreserveSig]
    int GetValue(ref NativeMethods.PROPERTYKEY pkey, out NativeMethods.PROPVARIANT pv);
    [PreserveSig]
    int SetValue(ref NativeMethods.PROPERTYKEY pkey, ref NativeMethods.PROPVARIANT pv);
    [PreserveSig]
    int Commit();
}