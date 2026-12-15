namespace ReunionLiterary.UI.Services;

/// <summary>
/// How often the document page works in the background (F-44, F-45.1): the status bar's word count refreshes every
/// <see cref="Tick"/>, and unsaved text goes to the user's draft once typing has paused for <see cref="DraftDelay"/>, or
/// after <see cref="DraftMaxWait"/> of steady typing. A host may register its own to change them; tests use short ones.
/// </summary>
public sealed record EditorTimings
{
    /// <summary>Every second, as TRWEdit3's status bar refreshed (F-45.1).</summary>
    public TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The draft is written this long after the last change.</summary>
    public TimeSpan DraftDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Steady typing still reaches the draft this often.</summary>
    public TimeSpan DraftMaxWait { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>The search page runs a search this long after the last key (F-60), so a result list follows the typing without a query per key.</summary>
    public TimeSpan SearchDelay { get; init; } = TimeSpan.FromMilliseconds(350);
}
