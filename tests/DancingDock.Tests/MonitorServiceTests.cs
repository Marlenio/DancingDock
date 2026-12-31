using DancingDock.Interop;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests the pure monitor value object; native monitor enumeration requires an
/// abstraction before it can be tested deterministically.
/// </summary>
public class MonitorServiceTests
{
    [Fact]
    public void MonitorInfo_Scale_UsesDpiOver96()
    {
        var bounds = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var info = new MonitorInfo("monitor", bounds, bounds, Dpi: 192, IsPrimary: true);

        Assert.Equal(2.0, info.Scale, 3);
    }
}
