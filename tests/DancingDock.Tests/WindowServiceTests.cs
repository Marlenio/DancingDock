using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests the zero-handle guards. Native style and z-order operations need a
/// Win32 abstraction for deterministic tests.
/// </summary>
public class WindowServiceTests
{
    [Fact]
    public void ZeroHandle_MenuAndRaiseOperations_AreNoOps()
    {
        Assert.Equal(IntPtr.Zero, WindowService.BeginMenuInput(IntPtr.Zero));
        WindowService.EndMenuInput(IntPtr.Zero, new IntPtr(1));
        WindowService.RaiseToTop(IntPtr.Zero);
    }
}
