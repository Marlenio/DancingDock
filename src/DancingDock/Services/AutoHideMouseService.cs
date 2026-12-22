using System.Runtime.InteropServices;
using DancingDock.Interop;

namespace DancingDock.Services;

/// <summary>
/// Event-driven cursor tracking via a low-level mouse hook, used by the
/// auto-hide feature. No polling required.
/// </summary>
public class AutoHideMouseService : IDisposable
{
    private IntPtr _hookId;
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private bool _disposed;

    /// <summary>Raised on every mouse move with the cursor position (physical pixels).</summary>
    public event Action<NativeMethods.POINT>? CursorMoved;

    public AutoHideMouseService()
    {
        _proc = HookCallback;
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc, IntPtr.Zero, 0);
        if (_hookId == IntPtr.Zero)
            Logger.Warn("Low-level mouse hook could not be installed; auto-hide will be unavailable.");
    }

    public bool IsAvailable => _hookId != IntPtr.Zero;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= NativeMethods.HC_ACTION && wParam == (IntPtr)NativeMethods.WM_MOUSEMOVE)
        {
            try
            {
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                CursorMoved?.Invoke(info.pt);
            }
            catch
            {
                // Never let hook exceptions propagate.
            }
        }
        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }
}