using ReunionLiterary.UI.Services;

namespace ReunionLiterary.UI.Tests;

public sealed class ShortcutTests
{
    [Fact]
    public void No_two_shortcuts_use_the_same_keys_F102() =>
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(s => (s.Modifiers, s.Code)).Distinct().Count());

    [Fact]
    public void Every_declared_shortcut_is_listed_in_the_help_F102()
    {
        var declared = typeof(Shortcuts).GetFields().Where(f => f.FieldType == typeof(Shortcut)).Select(f => (Shortcut)f.GetValue(null)!);
        Assert.Equal(declared.OrderBy(s => s.Keys), Shortcuts.All.OrderBy(s => s.Keys));
    }
}
