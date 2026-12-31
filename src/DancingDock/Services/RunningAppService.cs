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
    private readonly ConcurrentDictionary<IntPtr, string> _windowAumidCache = new();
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
            _windowAumidCache.Clear();

            var entries = new List<WindowEntry>();

            NativeMethods.EnumWindows((IntPtr hWnd, IntPtr lParam) =>
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(hWnd)) return true;
                    if (NativeMethods.IsIconic(hWnd)) return true;

                    int len = NativeMethods.GetWindowTextLength(hWnd);
                    string title = string.Empty;
                    if (len > 0)
                    {
                        var sb = new StringBuilder(len + 1);
                        NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
                        title = sb.ToString();
                    }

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
        if (!string.IsNullOrWhiteSpace(item.AppUserModelId) &&
            !string.IsNullOrWhiteSpace(entry.AppUserModelId))
        {
            // Two present but different AUMIDs identify different applications;
            // never let the executable-path fallback override that mismatch.
            if (string.Equals(item.AppUserModelId, entry.AppUserModelId, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        // Path matching is a fallback only when at least one AUMID is missing.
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
        // AUMIDs are window/property-store specific; one PID can own several
        // windows with different property stores.
        return _windowAumidCache.GetOrAdd(hWnd, _ => GetAppUserModelIdNative(hWnd));
    }

    private static string GetAppUserModelIdNative(IntPtr hWnd)
    {
        try
        {
            Guid iid = typeof(IPropertyStoreInterop).GUID;
            NativeMethods.SHGetPropertyStoreForWindow(hWnd, ref iid, out object storeObj);
            if (storeObj is not IPropertyStoreInterop store)
            {
                if (storeObj != null) Marshal.ReleaseComObject(storeObj);
                return string.Empty;
            }

            IntPtr pvBuffer = IntPtr.Zero;
            bool pvInitialized = false;
            try
            {
                var key = new NativeMethods.PROPERTYKEY
                {
                    fmtid = NativeMethods.PKEY_AppUserModel_ID,
                    pid = 5
                };

                // Use the native layout rather than a managed pointer-sized
                // approximation. The sequential PROPVARIANT supplies the correct
                // size and value-union offset on both x86 and x64.
                int pvSize = Marshal.SizeOf<NativeMethods.PROPVARIANT>();
                int valueOffset = (int)Marshal.OffsetOf<NativeMethods.PROPVARIANT>(
                    nameof(NativeMethods.PROPVARIANT.pwszVal));
                pvBuffer = Marshal.AllocHGlobal(pvSize);
                Marshal.Copy(new byte[pvSize], 0, pvBuffer, pvSize);
                Marshal.WriteInt16(pvBuffer, 0, (short)NativeMethods.VT_EMPTY);
                pvInitialized = true;

                int hr = store.GetValue(ref key, pvBuffer);
                ushort vt = (ushort)Marshal.ReadInt16(pvBuffer, 0);
                if (hr == 0 && vt == NativeMethods.VT_LPWSTR)
                {
                    IntPtr value = Marshal.ReadIntPtr(pvBuffer, valueOffset);
                    if (value != IntPtr.Zero)
                        return Marshal.PtrToStringUni(value) ?? string.Empty;
                }
            }
            finally
            {
                try
                {
                    if (pvBuffer != IntPtr.Zero && pvInitialized)
                    {
                        int clearHr = NativeMethods.PropVariantClear(pvBuffer);
                        if (clearHr != 0)
                            Logger.Warn($"PropVariantClear failed (HRESULT 0x{clearHr:X8}).");
                    }
                }
                finally
                {
                    if (pvBuffer != IntPtr.Zero) Marshal.FreeHGlobal(pvBuffer);
                    // Clear the variant before releasing its property store.
                    Marshal.ReleaseComObject(store);
                }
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
        if (!NativeMethods.SetForegroundWindow(match.Handle))
        {
            int error = Marshal.GetLastWin32Error();
            Logger.Warn($"SetForegroundWindow failed for HWND {match.Handle} (Win32 error {error}).");
            return false;
        }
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
        _windowAumidCache.Clear();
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
    int GetValue(ref NativeMethods.PROPERTYKEY pkey, IntPtr pv);
    [PreserveSig]
    int SetValue(ref NativeMethods.PROPERTYKEY pkey, ref NativeMethods.PROPVARIANT pv);
    [PreserveSig]
    int Commit();
}