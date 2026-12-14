using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// One universe as the views see it: its structure, its live nodes and its palette, with the rules that
/// decide what each view shows, what can be created where, and where a node may move (F-110.6, F-110.7).
/// Plain C#, built once per load and rebuilt after each write, so the Razor components stay thin.
/// </summary>
public sealed class UniverseModel
{
    private readonly Dictionary<Guid, NodeSnapshot> _nodes;
    private readonly ILookup<Guid, NodeSnapshot> _children;
    private readonly Dictionary<Guid, NodeTypeInfo> _types;
    private readonly Dictionary<(Guid Parent, Guid Child), ChildRuleInfo> _rules;

    private UniverseModel(
        UniverseSummary universe,
        UniverseStructureRows structure,
        IReadOnlyList<NodeSnapshot> nodes,
        IReadOnlyList<PaletteSlot> palette,
        IReadOnlyList<ReferenceSnapshot> filterReferences)
    {
        Universe = universe;
        Structure = structure;
        Palette = palette;
        FilterReferences = filterReferences;
        _nodes = nodes.ToDictionary(n => n.NodeId);
        Root = _nodes.TryGetValue(universe.RootNodeId, out var root)
            ? root
            : throw new ArgumentException("The nodes must include the universe's root.", nameof(nodes));

        // Nodes arrive in sibling order (A.5); the lookup keeps that order within each parent.
        _children = nodes.Where(n => n.ParentNodeId is not null).ToLookup(n => n.ParentNodeId!.Value);
        _types = structure.NodeTypes.ToDictionary(t => t.Id);
        _rules = structure.ChildRules.ToDictionary(r => (r.ParentNodeTypeId, r.ChildNodeTypeId));
    }

    public UniverseSummary Universe { get; }

    public UniverseStructureRows Structure { get; }

    public IReadOnlyList<PaletteSlot> Palette { get; }

    /// <summary>The live references of the view filters' reference types (F-23), loaded with the model.</summary>
    public IReadOnlyList<ReferenceSnapshot> FilterReferences { get; }

    public NodeSnapshot Root { get; }

    /// <summary>Builds the model.</summary>
    /// <param name="universe">The universe.</param>
    /// <param name="structure">Its structure rows.</param>
    /// <param name="nodes">Every live node of the universe, root included, in sibling order (<see cref="SnapshotService.GetUniverseNodesAsync"/>).</param>
    /// <param name="palette">Its tag palette.</param>
    /// <param name="filterReferences">The live references of the reference types its views filter by.</param>
    public static UniverseModel Create(
        UniverseSummary universe,
        UniverseStructureRows structure,
        IReadOnlyList<NodeSnapshot> nodes,
        IReadOnlyList<PaletteSlot> palette,
        IReadOnlyList<ReferenceSnapshot>? filterReferences = null)
    {
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(palette);
        return new UniverseModel(universe, structure, nodes, palette, filterReferences ?? []);
    }

    // ---- Lookups ----

    /// <summary>The views shown as tabs, in the structure's order (archived views are hidden).</summary>
    public IReadOnlyList<ViewInfo> Views => [.. Structure.Views.Where(v => !v.IsArchived)];

    public ViewInfo? View(string key) => Views.FirstOrDefault(v => v.Key == key);

    public NodeTypeInfo Type(Guid nodeTypeId) => _types[nodeTypeId];

    public NodeTypeInfo TypeOf(NodeSnapshot node) => _types[node.NodeTypeId];

    public NodeSnapshot? Node(Guid nodeId) => _nodes.GetValueOrDefault(nodeId);

    public ChildRuleInfo? Rule(Guid parentTypeId, Guid childTypeId) => _rules.GetValueOrDefault((parentTypeId, childTypeId));

    /// <summary>How <paramref name="node"/> appears under its parent; the root's own children use the root's rules.</summary>
    public ChildRuleInfo? RuleOf(NodeSnapshot node) =>
        node.ParentNodeId is { } parentId && _nodes.TryGetValue(parentId, out var parent) ? Rule(parent.NodeTypeId, node.NodeTypeId) : null;

    /// <summary>Every live child, in sibling order.</summary>
    public IEnumerable<NodeSnapshot> Children(Guid nodeId) => _children[nodeId];

    /// <summary>Whether <paramref name="ancestor"/> is <paramref name="node"/> or one of its ancestors.</summary>
    public bool IsSelfOrAncestor(Guid ancestor, Guid node)
    {
        for (Guid? id = node; id is { } current; id = Node(current)?.ParentNodeId)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The node's ancestors from the top level down, without the root (for breadcrumbs).</summary>
    public IReadOnlyList<NodeSnapshot> Ancestors(NodeSnapshot node)
    {
        var path = new List<NodeSnapshot>();
        for (var parent = node.ParentNodeId is { } p ? Node(p) : null; parent is not null && parent.NodeId != Root.NodeId; parent = parent.ParentNodeId is { } q ? Node(q) : null)
        {
            path.Add(parent);
        }

        path.Reverse();
        return path;
    }

    // ---- What a view shows (F-110.6, F-110.7) ----

    /// <summary>The types whose nodes appear at the top level of <paramref name="view"/>: their <c>ViewId</c> is the view and the root may hold them.</summary>
    public IReadOnlyList<NodeTypeInfo> TopLevelTypes(ViewInfo view) =>
        [.. Structure.NodeTypes.Where(t => t.ViewId == view.Id && Rule(Root.NodeTypeId, t.Id) is not null)];

    /// <summary>The top-level nodes of a view, optionally of one type, ordered by their rule.</summary>
    public IReadOnlyList<NodeSnapshot> TopLevelNodes(ViewInfo view, Guid? nodeTypeId = null)
    {
        var types = TopLevelTypes(view).Select(t => t.Id).ToHashSet();
        return Ordered(Root, Children(Root.NodeId).Where(n => types.Contains(n.NodeTypeId) && (nodeTypeId is null || n.NodeTypeId == nodeTypeId)));
    }

    /// <summary>The children shown under <paramref name="node"/> with <paramref name="display"/> (e.g. tree children for <see cref="ChildDisplay.Nested"/>).</summary>
    public IReadOnlyList<NodeSnapshot> ChildrenShown(NodeSnapshot node, ChildDisplay display) =>
        Ordered(node, Children(node.NodeId).Where(c => Rule(node.NodeTypeId, c.NodeTypeId)?.ChildDisplay == display));

    /// <summary>The child types that can be created under <paramref name="node"/> with <paramref name="display"/>, and their rules.</summary>
    public IReadOnlyList<ChildChoice> ChildChoices(NodeSnapshot node, ChildDisplay display) =>
        [.. Structure.ChildRules
            .Where(r => r.ParentNodeTypeId == node.NodeTypeId && r.ChildDisplay == display && !Type(r.ChildNodeTypeId).IsArchived)
            .Select(r => new ChildChoice(r, Type(r.ChildNodeTypeId)))
            .OrderBy(c => c.Type.SortOrder)];

    /// <summary>The view's top-level create buttons ("+ Series", F-11.1), one per top-level type.</summary>
    public IReadOnlyList<ChildChoice> TopLevelChoices(ViewInfo view) =>
        [.. TopLevelTypes(view).Where(t => !t.IsArchived).Select(t => new ChildChoice(Rule(Root.NodeTypeId, t.Id)!, t)).OrderBy(c => c.Type.SortOrder)];

    /// <summary>Whether a new child of <paramref name="nodeTypeId"/> fits under <paramref name="parent"/> (its rule and <c>MaxChildren</c>).</summary>
    public bool HasRoomFor(NodeSnapshot parent, Guid nodeTypeId) =>
        Rule(parent.NodeTypeId, nodeTypeId) is { } rule
        && (rule.MaxChildren is not { } max || Children(parent.NodeId).Count(c => c.NodeTypeId == nodeTypeId) < max);

    /// <summary>The view a node belongs to: its own type's view, or the view of its nearest ancestor that has one.</summary>
    public ViewInfo? ViewOf(NodeSnapshot node)
    {
        for (NodeSnapshot? n = node; n is not null && n.NodeId != Root.NodeId; n = n.ParentNodeId is { } p ? Node(p) : null)
        {
            if (TypeOf(n).ViewId is { } viewId)
            {
                return Structure.Views.FirstOrDefault(v => v.Id == viewId);
            }
        }

        return null;
    }

    /// <summary>
    /// Children in display order: those whose rule is manual in sibling order (A.5), then those whose rule is
    /// alphabetical by name (sort keys ignored; compared in C#, A.13 rule 3).
    /// </summary>
    private List<NodeSnapshot> Ordered(NodeSnapshot parent, IEnumerable<NodeSnapshot> children)
    {
        var list = children.ToList();
        var manual = list.Where(c => !IsAlphabetical(parent, c)).ToList();
        var alphabetical = list.Where(c => IsAlphabetical(parent, c))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.NodeId);
        return [.. manual, .. alphabetical];
    }

    private bool IsAlphabetical(NodeSnapshot parent, NodeSnapshot child) =>
        Rule(parent.NodeTypeId, child.NodeTypeId)?.Ordering == ChildOrdering.Alphabetical;

    /// <summary>
    /// The filter targets in <paramref name="ids"/> that <paramref name="view"/> still offers: a deleted target
    /// drops out, so the filter never hides everything for a book that's gone (F-23).
    /// </summary>
    public IReadOnlySet<Guid> LiveFilter(ViewInfo view, IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var targets = FilterTargets(view).Select(t => t.NodeId).ToHashSet();
        return ids.Where(targets.Contains).ToHashSet();
    }

    // ---- Moving (F-13) ----

    /// <summary>
    /// Whether <paramref name="node"/> may become a child of <paramref name="newParent"/>: the structure allows it there with the same display (a tree child stays a tree
    /// child, a top-level node stays top-level), it isn't its own descendant, the new parent has room, and the
    /// old parent keeps its <c>MinChildren</c>. The service checks the same rules again (A.4).
    /// </summary>
    public bool CanMoveInto(NodeSnapshot node, NodeSnapshot newParent)
    {
        if (node.ParentNodeId is not { } oldParentId || IsSelfOrAncestor(node.NodeId, newParent.NodeId))
        {
            return false;
        }

        var rule = Rule(newParent.NodeTypeId, node.NodeTypeId);
        var currentRule = RuleOf(node);
        if (rule is null || currentRule is null || rule.ChildDisplay != currentRule.ChildDisplay)
        {
            return false;
        }

        if (newParent.NodeId == oldParentId)
        {
            return true;
        }

        if (!HasRoomFor(newParent, node.NodeTypeId))
        {
            return false;
        }

        var oldParent = Node(oldParentId)!;
        return Rule(oldParent.NodeTypeId, node.NodeTypeId) is not { MinChildren: > 0 } oldRule
            || Children(oldParentId).Count(c => c.NodeTypeId == node.NodeTypeId) - 1 >= oldRule.MinChildren;
    }

    /// <summary>
    /// The move a drop on <paramref name="target"/> asks for (F-13), or null if the structure refuses it.
    /// <see cref="DropPosition.Into"/> makes it the target's last child; before and after put it next to the
    /// target. Under a parent whose children are alphabetical, a place has no meaning: it becomes the parent.
    /// </summary>
    public NodeMove? MoveFor(NodeSnapshot node, NodeSnapshot target, DropPosition position)
    {
        if (node.NodeId == target.NodeId)
        {
            return null;
        }

        if (position == DropPosition.Into)
        {
            return CanMoveInto(node, target) ? new NodeMove(node, target.NodeId, NodePosition.Last) : null;
        }

        if (target.ParentNodeId is not { } parentId || Node(parentId) is not { } parent || !CanMoveInto(node, parent))
        {
            return null;
        }

        // Alphabetical children have no place to choose: next to a sibling under the same parent changes nothing
        // (so it's no move at all), and under another parent it means "into" that parent.
        if (IsAlphabetical(parent, node))
        {
            return node.ParentNodeId == parentId ? null : new NodeMove(node, parentId, NodePosition.Last);
        }

        // Next to an alphabetical sibling, the order shown is by name, so a place among the keys means nothing either.
        if (IsAlphabetical(parent, target))
        {
            return node.ParentNodeId == parentId ? null : new NodeMove(node, parentId, NodePosition.Last);
        }

        var place = position == DropPosition.Before ? NodePosition.Before(target.NodeId) : NodePosition.After(target.NodeId);
        return new NodeMove(node, parentId, place);
    }

    /// <summary>The nodes a "Move into…" choice offers (F-13): every node that <see cref="CanMoveInto"/> allows, except the current parent.</summary>
    public IReadOnlyList<NodeSnapshot> MoveIntoChoices(NodeSnapshot node) =>
        [.. _nodes.Values.Where(n => n.NodeId != node.ParentNodeId && CanMoveInto(node, n))
            .OrderBy(n => n.NodeId == Root.NodeId ? 0 : 1).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>
    /// The previous and next siblings shown with <paramref name="node"/> (same parent and display), for Up, Down
    /// and Indent. With <paramref name="visible"/>, only siblings it accepts count (a filtered list steps over
    /// what it hides).
    /// </summary>
    public (NodeSnapshot? Previous, NodeSnapshot? Next) Neighbours(NodeSnapshot node, Func<NodeSnapshot, bool>? visible = null)
    {
        if (node.ParentNodeId is not { } parentId || Node(parentId) is not { } parent || RuleOf(node) is not { } rule)
        {
            return (null, null);
        }

        // At the top level, the nodes shown together: the view's (one type per tab in a TabbedLists view).
        var view = ViewOf(node);
        var siblings = parent.NodeId == Root.NodeId
            ? Ordered(parent, Children(parentId).Where(c =>
                TypeOf(c).ViewId == TypeOf(node).ViewId && Rule(parent.NodeTypeId, c.NodeTypeId) is not null
                && (view?.Kind != ViewKind.TabbedLists || c.NodeTypeId == node.NodeTypeId)))
            : ChildrenShown(parent, rule.ChildDisplay);
        if (visible is not null)
        {
            siblings = [.. siblings.Where(s => s.NodeId == node.NodeId || visible(s))];
        }

        var index = siblings.ToList().FindIndex(s => s.NodeId == node.NodeId);
        return (index > 0 ? siblings[index - 1] : null, index >= 0 && index < siblings.Count - 1 ? siblings[index + 1] : null);
    }

    // ---- Reference filter (F-23) and links (F-24) ----

    /// <summary>The nodes a view's reference filter offers (e.g. every book): the targets its reference rules name.</summary>
    public IReadOnlyList<NodeSnapshot> FilterTargets(ViewInfo view)
    {
        if (view.FilterReferenceTypeId is not { } referenceTypeId)
        {
            return [];
        }

        var targetTypes = Structure.ReferenceRules
            .Where(r => r.ReferenceTypeId == referenceTypeId && r.TargetNodeTypeId is not null)
            .Select(r => r.TargetNodeTypeId!.Value).ToHashSet();
        return [.. TreeOrder().Where(n => targetTypes.Contains(n.NodeTypeId))];
    }

    /// <summary>
    /// Whether <paramref name="node"/> passes a reference filter with <paramref name="selected"/> targets
    /// checked: it has a live reference of the view's type to one of them. With nothing checked, everything passes.
    /// </summary>
    public bool PassesFilter(ViewInfo view, NodeSnapshot node, IReadOnlySet<Guid> selected)
    {
        if (view.FilterReferenceTypeId is not { } referenceTypeId || selected.Count == 0)
        {
            return true;
        }

        return FilterReferences.Any(r => r.ReferenceTypeId == referenceTypeId && r.SourceNodeId == node.NodeId && r.ValidTo is null && selected.Contains(r.TargetNodeId));
    }

    /// <summary>
    /// The links a node can have with other nodes through reference rules that name both types (F-24): e.g. a
    /// person "appears in" books, and a book "features" people. Rules with an open end (any type) are document
    /// references, edited with the document (Phase 5).
    /// </summary>
    public IReadOnlyList<LinkKind> LinkKinds(NodeSnapshot node)
    {
        var kinds = new List<LinkKind>();
        foreach (var type in Structure.ReferenceTypes.Where(t => !t.IsArchived))
        {
            var rules = Structure.ReferenceRules.Where(r => r.ReferenceTypeId == type.Id && r.SourceNodeTypeId is not null && r.TargetNodeTypeId is not null).ToList();
            var targets = rules.Where(r => r.SourceNodeTypeId == node.NodeTypeId).Select(r => r.TargetNodeTypeId!.Value).Distinct().ToList();
            if (targets.Count > 0)
            {
                kinds.Add(new LinkKind(type, IsForward: true, [.. targets.Select(Type).OrderBy(t => t.SortOrder)]));
            }

            var sources = rules.Where(r => r.TargetNodeTypeId == node.NodeTypeId).Select(r => r.SourceNodeTypeId!.Value).Distinct().ToList();
            if (sources.Count > 0)
            {
                kinds.Add(new LinkKind(type, IsForward: false, [.. sources.Select(Type).OrderBy(t => t.SortOrder)]));
            }
        }

        return kinds;
    }

    /// <summary>Every live node of the given types, in tree order (depth-first from the root).</summary>
    public IReadOnlyList<NodeSnapshot> NodesOfTypes(IEnumerable<Guid> nodeTypeIds)
    {
        var types = nodeTypeIds.ToHashSet();
        return [.. TreeOrder().Where(n => types.Contains(n.NodeTypeId))];
    }

    private IEnumerable<NodeSnapshot> TreeOrder()
    {
        var stack = new Stack<NodeSnapshot>([Root]);
        while (stack.TryPop(out var node))
        {
            yield return node;
            foreach (var child in Enumerable.Reverse(Ordered(node, Children(node.NodeId))))
            {
                stack.Push(child);
            }
        }
    }

    // ---- Colors (A.7, F-70, F-71) ----

    /// <summary>A palette slot's color as CSS; black if the slot is missing.</summary>
    public string PaletteCss(int slot) => Palette.FirstOrDefault(p => p.Slot == slot) is { } p ? CssColors.ToCss(p.ColorHex) : "#000000";

    /// <summary>The row tint for a tag (F-71): its background color, see-through; none for slot 0 ("no highlight").</summary>
    public string? TintCss(Tag tag) => tag.HasHighlight ? CssColors.ToCss(Palette.FirstOrDefault(p => p.Slot == tag.Background)?.ColorHex ?? "#000000", alpha: 0x55) : null;
}

/// <summary>A child type that can be created under a parent, with the rule that allows it.</summary>
public sealed record ChildChoice(ChildRuleInfo Rule, NodeTypeInfo Type)
{
    /// <summary>The button's text: the rule's label ("Create Series below"), else "+ Series".</summary>
    public string Label => string.IsNullOrWhiteSpace(Rule.CreateLabel) ? $"+ {Type.Name}" : Rule.CreateLabel!;
}

/// <summary>A move the user asked for: the node, its new parent and its place there.</summary>
public sealed record NodeMove(NodeSnapshot Node, Guid NewParentId, NodePosition Position);

/// <summary>Where a dragged node lands relative to the row it's dropped on (F-13).</summary>
public enum DropPosition
{
    Before,
    Into,
    After,
}

/// <summary>A kind of link a node can have (F-24): a reference type, its direction from the node, and the types at the other end.</summary>
public sealed record LinkKind(ReferenceTypeInfo ReferenceType, bool IsForward, IReadOnlyList<NodeTypeInfo> OtherTypes)
{
    /// <summary>Identifies the kind across model reloads (the record itself holds a list, so it compares by reference).</summary>
    public string Key => $"{ReferenceType.Id:N}:{(IsForward ? "out" : "in")}";

    /// <summary>"Appears in" from a person; "Features" from a book.</summary>
    public string Label
    {
        get
        {
            var label = IsForward ? ReferenceType.ForwardLabel : ReferenceType.ReverseLabel;
            return label.Length == 0 ? ReferenceType.Name : char.ToUpperInvariant(label[0]) + label[1..];
        }
    }
}
