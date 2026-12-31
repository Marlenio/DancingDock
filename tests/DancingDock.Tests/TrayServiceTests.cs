using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests tray event forwarding without installing a native notification icon.
/// </summary>
public class TrayServiceTests
{
    [Fact]
    public void ShowContextMenu_RaisesContextMenuRequested()
    {
        using var service = new TrayService();
        bool requested = false;
        service.ContextMenuRequested += () => requested = true;

        service.ShowContextMenu();

        Assert.True(requested);
    }
}
