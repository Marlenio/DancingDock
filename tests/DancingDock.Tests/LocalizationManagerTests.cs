using System.Collections.Generic;
using System.Globalization;
using DancingDock.Localization;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the IT/EN localization manager. Uses fresh instances to avoid
/// touching the shared LocalizationManager.Current.
/// </summary>
public class LocalizationManagerTests
{
    private static Dictionary<string, string> Table(string name) =>
        (Dictionary<string, string>)typeof(LocalizationManager)
            .GetField(name, System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static)!
            .GetValue(null)!;

    [Fact]
    public void DefaultLanguage_IsEnOrIt()
    {
        var loc = new LocalizationManager();
        Assert.Contains(loc.Language, new[] { "en", "it" });
    }

    [Fact]
    public void SetLanguage_Italian_ResolvesIt()
    {
        var loc = new LocalizationManager("en");
        loc.SetLanguage("it");
        Assert.Equal("it", loc.Language);
    }

    [Fact]
    public void SetLanguage_CultureString_ResolvesTwoLetter()
    {
        var loc = new LocalizationManager("en");
        loc.SetLanguage("it-IT");
        Assert.Equal("it", loc.Language);
    }

    [Fact]
    public void SetLanguage_Unknown_FallsBackToSystemCulture()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("it-IT");
            var loc = new LocalizationManager("en");
            loc.SetLanguage("fr");
            Assert.Equal("it", loc.Language);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Get_KnownKey_DiffersBetweenLanguages()
    {
        var loc = new LocalizationManager("en");
        string en = loc.Get("Settings");
        loc.SetLanguage("it");
        string it = loc.Get("Settings");

        Assert.False(string.IsNullOrEmpty(en));
        Assert.False(string.IsNullOrEmpty(it));
        // "Settings" is translated in Italian.
        Assert.NotEqual(en, it);
    }

    [Fact]
    public void Get_UnknownKey_ReturnsKey()
    {
        var loc = new LocalizationManager("en");
        Assert.Equal("Totally_Unknown_Key", loc.Get("Totally_Unknown_Key"));
    }

    [Fact]
    public void Get_MissingInItalian_FallsBackToEnglish()
    {
        // The production tables currently have the same keys. Inject a unique
        // English-only key temporarily so the fallback path is exercised without
        // changing application source.
        var en = Table("En");
        var it = Table("It");
        string key = "Test_EnglishOnly_" + Guid.NewGuid().ToString("N");
        en[key] = "English fallback";
        try
        {
            Assert.False(it.ContainsKey(key));
            var loc = new LocalizationManager("it");
            Assert.Equal("English fallback", loc.Get(key));
        }
        finally
        {
            en.Remove(key);
        }
    }

    [Fact]
    public void Format_SubstitutesArguments()
    {
        var loc = new LocalizationManager("en");
        string result = loc.Format("Test_Format_{0}_{1}", "alpha", 42);
        // The format string itself contains the placeholders; verify string.Format works.
        Assert.Contains("alpha", result);
        Assert.Contains("42", result);
    }

    [Fact]
    public void LanguageChanged_EventFires()
    {
        var loc = new LocalizationManager("en");
        bool fired = false;
        loc.LanguageChanged += () => fired = true;

        loc.SetLanguage("it");
        Assert.True(fired);

        fired = false;
        loc.SetLanguage("it"); // same language: no event
        Assert.False(fired);
    }

    [Fact]
    public void Current_IsNeverNull()
    {
        Assert.NotNull(LocalizationManager.Current);
    }
}