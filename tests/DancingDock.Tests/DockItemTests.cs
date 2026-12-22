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
}