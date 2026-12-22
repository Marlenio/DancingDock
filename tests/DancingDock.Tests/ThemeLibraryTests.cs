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
        Assert.Equal(7, themes.Count);
    }

    [Theory]
    [InlineData("Glass 3D")]
    [InlineData("Frosted Glass")]
    [InlineData("Dark Glass")]
    [InlineData("Minimal")]
    [InlineData("Neon")]
    [InlineData("Aero Glass")]
    [InlineData("Royal Glass")]
    public void BuiltInThemes_HasExpectedNames(string name)
    {
        var themes = ThemeLibrary.GetBuiltInThemes();
        Assert.Contains(themes, t => t.Name == name);
    }

    [Fact]
    public void GetTheme_ByName_ReturnsThatTheme()
    {
        var theme = ThemeLibrary.GetTheme("Neon", Array.Empty<DockTheme>());
        Assert.Equal("Neon", theme.Name);
    }

    [Fact]
    public void GetTheme_CaseInsensitive()
    {
        var theme = ThemeLibrary.GetTheme("neon", Array.Empty<DockTheme>());
        Assert.Equal("Neon", theme.Name);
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
        var custom = new DockTheme { Name = "Neon", BarColor = "#123456" };
        var theme = ThemeLibrary.GetTheme("Neon", new[] { custom });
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