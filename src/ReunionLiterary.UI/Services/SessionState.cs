using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// UI state kept only for this session (UI layout decisions, "State when switching"): tree expansion, the
/// open sub-tab per view, the splitter width. Scoped, so one per Blazor circuit or app window; lost on
/// restart. What survives restarts goes to <see cref="Data.Services.PreferenceService"/> instead.
/// </summary>
public sealed class SessionState
{
    private readonly Dictionary<(Guid Universe, string View), HashSet<Guid>> _expanded = [];
    private readonly Dictionary<(Guid Universe, string View), string> _subTabs = [];

    /// <summary>The side panel's width in the wide layout, as a percentage of the window.</summary>
    public double PanelPercent { get; set; } = 60;

    /// <summary>Which layout the window is in (set by <c>MainLayout</c> from CSS media queries).</summary>
    public LayoutMode Layout
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                LayoutChanged?.Invoke();
            }
        }
    } = LayoutMode.Wide;

    /// <summary>Raised when <see cref="Layout"/> changes, so pages can re-render for it.</summary>
    public event Action? LayoutChanged;

    /// <summary>The color theme showing (<c>MainLayout</c> reads the saved one at startup and draws it).</summary>
    public AppTheme Theme
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                ThemeChanged?.Invoke();
            }
        }
    } = AppThemes.Default;

    /// <summary>Raised when <see cref="Theme"/> changes, so the layout can switch stylesheets.</summary>
    public event Action? ThemeChanged;

    /// <summary>
    /// The universe the page in front belongs to (set by the universe's pages), so Quick open and Quick add (F-48, F-25)
    /// know where to look. Null on the dashboard.
    /// </summary>
    public Guid? CurrentUniverse { get; set; }

    private readonly HashSet<Guid> _unlocked = [];

    /// <summary>Whether a protected universe was unlocked for editing in this session (F-05.5).</summary>
    public bool IsUnlocked(Guid universeId) => _unlocked.Contains(universeId);

    /// <summary>"Unlock for this session": lasts until the app window or browser circuit ends; every open page of it reloads.</summary>
    public void Unlock(Guid universeId)
    {
        _unlocked.Add(universeId);
        NotifyUniverseChanged(universeId);
    }

    /// <summary>Raised to open Quick open (F-48): by its top-bar button or its shortcut.</summary>
    public event Action? QuickOpenRequested;

    /// <summary>Raised to open Quick add concept (F-25).</summary>
    public event Action? QuickAddRequested;

    /// <summary>Raised after something outside a page's own writes changed a universe (Quick add), so open lists reload (F-25.3).</summary>
    public event Action<Guid>? UniverseChanged;

    public void RequestQuickOpen() => QuickOpenRequested?.Invoke();

    public void RequestQuickAdd() => QuickAddRequested?.Invoke();

    public void NotifyUniverseChanged(Guid universeId) => UniverseChanged?.Invoke(universeId);

    /// <summary>The tree nodes expanded in a view. A node with no entry yet is expanded down to <see cref="DefaultExpandDepth"/>.</summary>
    public HashSet<Guid> Expanded(Guid universeId, string viewKey)
    {
        if (!_expanded.TryGetValue((universeId, viewKey), out var set))
        {
            set = [];
            _expanded[(universeId, viewKey)] = set;
        }

        return set;
    }

    /// <summary>Whether a view's expansion state was set up yet (the first visit expands the top levels).</summary>
    public bool HasExpansion(Guid universeId, string viewKey) => _expanded.ContainsKey((universeId, viewKey));

    /// <summary>Levels expanded on a view's first visit.</summary>
    public const int DefaultExpandDepth = 2;

    public string? SubTab(Guid universeId, string viewKey) => _subTabs.GetValueOrDefault((universeId, viewKey));

    public void SetSubTab(Guid universeId, string viewKey, string typeKey) => _subTabs[(universeId, viewKey)] = typeKey;
}

/// <summary>The three responsive layouts (W-12, UI layout decisions).</summary>
public enum LayoutMode
{
    /// <summary>≥ 1024px: two panes side by side.</summary>
    Wide,

    /// <summary>600–1023px: the side panel is a drawer over the list.</summary>
    Medium,

    /// <summary>&lt; 600px: one pane at a time, view tabs at the bottom.</summary>
    Narrow,
}
