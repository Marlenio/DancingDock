using DancingDock.Models;
using DancingDock.Themes;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the built-in theme library.
/// </summary>
public class ThemeLibraryTests
{
    [Fact]
    public void BuiltInThemes_ContainsAllBuiltInThemes()
    {
        var themes = ThemeLibrary.GetBuiltInThemes();
        Assert.Equal(6, themes.Count);
    }

    [Theory]
    [InlineData("Glass 3D")]
    [InlineData("Frosted Glass")]
    [InlineData("Dark Glass")]
    [InlineData("Minimal")]
    [InlineData("Aero Glass")]
    [InlineData("Royal Glass")]
    public void BuiltInThemes_HasExpectedNames(string name)
    {
        var themes = ThemeLibrary.GetBuiltInThemes();
        Assert.Contains(themes, t => t.Name == name);
    }

    [Fact]
    public void BuiltInThemes_NeonRemoved()
    {
        // The Neon theme was removed at the user's request: it must no longer be
        // offered, and asking for it falls back to the first built-in theme.
        var themes = ThemeLibrary.GetBuiltInThemes();
        Assert.DoesNotContain(themes, t => t.Name == "Neon");
        var fallback = ThemeLibrary.GetTheme("Neon", Array.Empty<DockTheme>());
        Assert.Equal(themes[0].Name, fallback.Name);
    }

    [Fact]
    public void GetTheme_ByName_ReturnsThatTheme()
    {
        var theme = ThemeLibrary.GetTheme("Dark Glass", Array.Empty<DockTheme>());
        Assert.Equal("Dark Glass", theme.Name);
    }

    [Fact]
    public void GetTheme_CaseInsensitive()
    {
        var theme = ThemeLibrary.GetTheme("dark glass", Array.Empty<DockTheme>());
        Assert.Equal("Dark Glass", theme.Name);
    }

    [Fact]
    public void GetTheme_Unknown_FallsBackToFirstBuiltIn()
    {
        var fallback = ThemeLibrary.GetTheme("DoesNotExist", Array.Empty<DockTheme>());
        var first = ThemeLibrary.GetBuiltInThemes()[0];
        Assert.Equal(first.Name, fallback.Name);
    }

    [Fact]
    public void GetTheme_CustomTheme_TakesPrecedence()
    {
        var custom = new DockTheme { Name = "MyCustom", BarColor = "#123456" };
        var theme = ThemeLibrary.GetTheme("MyCustom", new[] { custom });
        Assert.Equal("#123456", theme.BarColor);
    }

    [Fact]
    public void Themes_HaveRequiredFields()
    {
        foreach (var theme in ThemeLibrary.GetBuiltInThemes())
        {
            Assert.False(string.IsNullOrEmpty(theme.Name));
            Assert.NotNull(theme.BarColor);
            Assert.NotNull(theme.PedestalColorTop);
        }
    }
}