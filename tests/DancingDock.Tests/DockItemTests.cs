using DancingDock.Models;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the DockItem model (clone semantics, defaults).
/// </summary>
public class DockItemTests
{
    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var original = new DockItem
        {
            Name = "Notepad",
            Target = @"C:\Windows\System32\notepad.exe",
            Arguments = "--flag",
            Description = "Plain text editor"
        };

        var clone = original.Clone();

        Assert.NotSame(original, clone);
        Assert.Equal(original.Name, clone.Name);
        Assert.Equal(original.Target, clone.Target);
        Assert.Equal(original.Arguments, clone.Arguments);
        Assert.Equal(original.Description, clone.Description);
    }

    [Fact]
    public void Clone_MutationsDoNotAffectOriginal()
    {
        var original = new DockItem { Name = "A", Target = "x.exe" };
        var clone = original.Clone();

        clone.Name = "B";
        clone.Target = "y.exe";

        Assert.Equal("A", original.Name);
        Assert.Equal("x.exe", original.Target);
    }

    [Fact]
    public void Clone_DoesNotCopyPropertyChangedSubscribers()
    {
        var original = new DockItem { Name = "A" };
        int originalNotifications = 0;
        int cloneNotifications = 0;
        original.PropertyChanged += (_, _) => originalNotifications++;

        var clone = original.Clone();
        clone.PropertyChanged += (_, _) => cloneNotifications++;

        clone.Name = "B";
        Assert.Equal(0, originalNotifications);
        Assert.Equal(1, cloneNotifications);

        original.Name = "C";
        Assert.Equal(1, originalNotifications);
        Assert.Equal(1, cloneNotifications);
    }

    [Fact]
    public void Clone_PreservesId()
    {
        var original = new DockItem { Name = "A" };
        var clone = original.Clone();
        Assert.Equal(original.Id, clone.Id);
    }

    [Fact]
    public void Defaults_AreSensible()
    {
        var item = new DockItem();

        Assert.NotEqual(Guid.Empty, item.Id);
        Assert.Equal(DockItemType.Application, item.Kind);
    }

    [Fact]
    public void PropertyChanged_FiresOnNameChange()
    {
        var item = new DockItem { Name = "A" };
        string? changedProperty = null;
        item.PropertyChanged += (_, e) => changedProperty = e.PropertyName;

        item.Name = "B";

        Assert.Equal(nameof(DockItem.Name), changedProperty);
    }

    /// <summary>
    /// The launch-effect slider scales the displacement only, and its middle step
    /// is what the effects were always drawn with, so upgrading a config cannot
    /// change the look. The top of the slider is the big throw (3.5×). Values are
    /// monotonic and out-of-range ones are clamped.
    /// </summary>
    [Fact]
    public void LaunchEffectAmplitude_ScalesTheDisplacementAndClamps()
    {
        Assert.Equal(0.2, AppSettings.LaunchEffectAmplitude(AppSettings.LaunchEffectStrengthMin), 3);
        Assert.Equal(1.0, AppSettings.LaunchEffectAmplitude(AppSettings.LaunchEffectStrengthDefault), 3);
        Assert.Equal(3.5, AppSettings.LaunchEffectAmplitude(AppSettings.LaunchEffectStrengthMax), 3);
        Assert.Equal(0.2, AppSettings.LaunchEffectAmplitude(-4), 3);
        Assert.Equal(3.5, AppSettings.LaunchEffectAmplitude(99), 3);

        double previous = 0;
        for (int step = AppSettings.LaunchEffectStrengthMin; step <= AppSettings.LaunchEffectStrengthMax; step++)
        {
            double amplitude = AppSettings.LaunchEffectAmplitude(step);
            Assert.True(amplitude > previous, $"step {step} must be stronger than {step - 1}");
            previous = amplitude;
        }
    }

    [Fact]
    public void AppSettings_BehaviourDefaults_KeepTheHistoricalBehaviour()
    {
        var settings = new AppSettings();

        // Click-only activation and the neutral launch effect: what the app did
        // before these options existed.
        Assert.Equal(BarActivationMode.OnClick, settings.BarActivationMode);
        Assert.Equal(5, settings.LaunchEffectStrength);
    }
}
