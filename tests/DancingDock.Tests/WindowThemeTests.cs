using DancingDock.Themes;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// The "Window theme" option must resolve deterministically: an explicit choice
/// wins over the Windows setting, anything unknown behaves like "auto".
/// </summary>
public class WindowThemeTests
{
    [Theory]
    [InlineData("light", true, WindowTheme.Mode.Light)]
    [InlineData("light", false, WindowTheme.Mode.Light)]
    [InlineData("dark", true, WindowTheme.Mode.Dark)]
    [InlineData("dark", false, WindowTheme.Mode.Dark)]
    [InlineData("auto", true, WindowTheme.Mode.Dark)]
    [InlineData("auto", false, WindowTheme.Mode.Light)]
    [InlineData("", true, WindowTheme.Mode.Dark)]
    [InlineData("", false, WindowTheme.Mode.Light)]
    [InlineData(null, true, WindowTheme.Mode.Dark)]
    [InlineData(null, false, WindowTheme.Mode.Light)]
    [InlineData("DARK", false, WindowTheme.Mode.Dark)]
    [InlineData("  Light  ", true, WindowTheme.Mode.Light)]
    // A typo or a value from a future version must never silently force dark.
    [InlineData("cobalt", false, WindowTheme.Mode.Light)]
    [InlineData("cobalt", true, WindowTheme.Mode.Dark)]
    public void Resolve_follows_setting_then_system(string? setting, bool systemDark, WindowTheme.Mode expected)
        => Assert.Equal(expected, WindowTheme.Resolve(setting, systemDark));

    [Fact]
    public void SettingConstants_match_the_settings_combo_tags()
    {
        Assert.Equal("auto", WindowTheme.SettingAuto);
        Assert.Equal("light", WindowTheme.SettingLight);
        Assert.Equal("dark", WindowTheme.SettingDark);
    }
}
