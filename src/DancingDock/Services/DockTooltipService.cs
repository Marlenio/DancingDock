using System.Windows;
using System.Windows.Threading;
using DancingDock.Models;
using DancingDock.ViewModels;
using DancingDock.Views;

namespace DancingDock.Services;

/// <summary>
/// Centralized hover-tooltip service (user request). Shows a tooltip for both
/// application icons and widgets after a configurable delay; widgets carry an
/// extra live-data line. The look (opacity, font, color) comes from settings.
/// The dock window owns one instance and feeds it hover events.
/// </summary>
public class DockTooltipService
{
    private readonly MainViewModel _vm;
    private DispatcherTimer? _timer;
    private TooltipWindow? _tooltip;
    private TooltipTarget? _pending;

    /// <summary>
    /// Everything needed to build and place one tooltip, captured at hover time
    /// so the delayed show uses fresh data (widget values change every second).
    /// </summary>
    public readonly struct TooltipTarget
    {
        /// <summary>The docked item (name/description shown in the tooltip).</summary>
        public DockItem Item { get; init; }
        /// <summary>
        /// Live data line for widgets; null for application items. Evaluated at
        /// show time (not schedule time) so the value is as fresh as possible.
        /// </summary>
        public Func<string?>? WidgetInfo { get; init; }
        /// <summary>
        /// Returns the animated center of the hovered element in dock-window
        /// coordinates. Called at show time so the tooltip tracks magnification.
        /// </summary>
        public Func<double>? CenterWin { get; init; }
        /// <summary>
        /// Returns the animated outer edge of the hovered element (the side the
        /// tooltip is shown on) in dock-window coordinates, so the tooltip sits
        /// close to the icon instead of beyond the whole dock window. Null falls
        /// back to the window-edge placement.
        /// </summary>
        public Func<double>? EdgeWin { get; init; }
    }

    public DockTooltipService(MainViewModel vm) => _vm = vm;

    /// <summary>Starts the delay timer for the given target; cancels any pending one.</summary>
    public void Schedule(TooltipTarget target)
    {
        if (!_vm.Settings.TooltipsEnabled) return;

        _pending = target;
        _timer ??= new DispatcherTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, _vm.Settings.TooltipDelayMs));
        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _timer!.Tick -= OnTick;

        if (_pending is { } target)
            Show(target);
        _pending = null;
    }

    /// <summary>
    /// Shows the tooltip immediately, bypassing the delay. Used by the
    /// --debug-tooltip verification hook (and could back a "preview" action).
    /// </summary>
    public void ShowNow(TooltipTarget target) => Show(target);

    /// <summary>Shows the tooltip immediately (used by the delayed tick).</summary>
    private void Show(TooltipTarget target)
    {
        if (!_vm.Settings.TooltipsEnabled) return;
        Hide();

        var tooltip = new TooltipWindow(target.Item, _vm, target.WidgetInfo?.Invoke()) { Owner = null };
        tooltip.ShowAt(_anchor!, target.CenterWin?.Invoke() ?? 0, target.EdgeWin?.Invoke());
        _tooltip = tooltip;
    }

    /// <summary>
    /// The dock window that hosts the tooltips. Set once by the owner; the
    /// service positions tooltips relative to it.
    /// </summary>
    private Window? _anchor;

    public void SetAnchor(Window anchor) => _anchor = anchor;

    /// <summary>Cancels any pending show and closes the visible tooltip.</summary>
    public void Hide()
    {
        _timer?.Stop();
        if (_timer != null) _timer.Tick -= OnTick;
        _pending = null;
        _tooltip?.Close();
        _tooltip = null;
    }
}