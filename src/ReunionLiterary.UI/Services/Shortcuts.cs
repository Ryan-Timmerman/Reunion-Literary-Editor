using Toolbelt.Blazor.HotKeys2;

namespace ReunionLiterary.UI.Services;

/// <summary>A keyboard shortcut (F-102): what registers it and what the help lists are the same object, so they can't disagree.</summary>
/// <param name="Modifiers">Ctrl, Shift.</param>
/// <param name="Code">The key.</param>
/// <param name="Description">What it does.</param>
/// <param name="Keys">As the help shows it.</param>
/// <param name="Where">Where it works.</param>
public sealed record Shortcut(ModCode Modifiers, Code Code, string Keys, string Description, string Where);

/// <summary>
/// Every shortcut the app has. F1 and F2 (TRWEdit3's) belong to the browser, so they aren't used.
/// </summary>
public static class Shortcuts
{
    private const string InUniverse = "Any page of a universe";

    public static readonly Shortcut QuickOpen = new(ModCode.Ctrl, Code.K, "Ctrl+K", "Quick open a document", InUniverse);
    public static readonly Shortcut QuickAdd = new(ModCode.Ctrl | ModCode.Shift, Code.K, "Ctrl+Shift+K", "Quick add a concept", InUniverse);
    public static readonly Shortcut Save = new(ModCode.Ctrl, Code.S, "Ctrl+S", "Save the document", "A document");
    public static readonly Shortcut Help = new(ModCode.Ctrl, Code.Slash, "Ctrl+/", "Show these shortcuts", "Everywhere");

    public static IReadOnlyList<Shortcut> All { get; } = [QuickOpen, QuickAdd, Save, Help];

    /// <summary>Registers <paramref name="shortcut"/>; it works while a text box has the focus too.</summary>
    public static HotKeysContext Add(this HotKeysContext context, Shortcut shortcut, Func<ValueTask> action)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(shortcut);
        return context.Add(shortcut.Modifiers, shortcut.Code, action, new HotKeyOptions { Exclude = Exclude.None, Description = shortcut.Description });
    }
}
