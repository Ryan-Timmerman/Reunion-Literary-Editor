using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Services;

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
    /// <param name="readOnly">Why the user may not edit it, or null if they may.</param>
    public static UniverseModel Create(
        UniverseSummary universe,
        UniverseStructureRows structure,
        IReadOnlyList<NodeSnapshot> nodes,
        IReadOnlyList<PaletteSlot> palette,
        IReadOnlyList<ReferenceSnapshot>? filterReferences = null,
        ReadOnlyReason? readOnly = null)
    {
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(palette);
        return new UniverseModel(universe, structure, nodes, palette, filterReferences ?? []) { ReadOnly = readOnly };
    }

    // ---- What the user may do (W-03, F-05.5) ----

    /// <summary>Why this universe is read-only for this user right now, or null if they may edit it.</summary>
    public ReadOnlyReason? ReadOnly { get; private init; }

    /// <summary>How many nodes the universe has in this view, not counting its root: "how much existed then" for a past time (F-108.3).</summary>
    public int ItemCount => _nodes.Count - 1;

    /// <summary>Whether the user may change anything here. Every create button, move and edit asks this (the services check again).</summary>
    public bool CanWrite => ReadOnly is null;

    // ---- Lookups ----

    /// <summary>The views shown as tabs, in the structure's order (archived views are hidden).</summary>
    public IReadOnlyList<ViewInfo> Views => [.. Structure.Views.Where(v => !v.IsArchived)];

    public ViewInfo? View(string key) => Views.FirstOrDefault(v => v.Key == key);

    public NodeTypeInfo Type(Guid nodeTypeId) => _types[nodeTypeId];

    public NodeTypeInfo TypeOf(NodeSnapshot node) => _types[node.NodeTypeId];

    public NodeSnapshot? Node(Guid nodeId) => _nodes.GetValueOrDefault(nodeId);

    /// <summary>
    /// The rule for this pair, archived or not: it says how existing nodes appear (A.12). Anything that adds or moves a node
    /// must also check <see cref="ChildRuleInfo.IsArchived"/>, because an archived rule allows nothing new.
    /// </summary>
    public ChildRuleInfo? Rule(Guid parentTypeId, Guid childTypeId) => _rules.GetValueOrDefault((parentTypeId, childTypeId));

    /// <summary>The reference rules that allow new references (archived ones don't, A.12).</summary>
    private IEnumerable<ReferenceRuleInfo> LiveReferenceRules => Structure.ReferenceRules.Where(r => !r.IsArchived);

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
        [.. Structure.NodeTypes.Where(t => !t.IsArchived && t.ViewId == view.Id && Rule(Root.NodeTypeId, t.Id) is not null)];

    /// <summary>The top-level nodes of a view, optionally of one type, ordered by their rule.</summary>
    public IReadOnlyList<NodeSnapshot> TopLevelNodes(ViewInfo view, Guid? nodeTypeId = null)
    {
        var types = TopLevelTypes(view).Select(t => t.Id).ToHashSet();
        return Ordered(Root, Children(Root.NodeId).Where(n => types.Contains(n.NodeTypeId) && (nodeTypeId is null || n.NodeTypeId == nodeTypeId)));
    }

    /// <summary>The children shown under <paramref name="node"/> with <paramref name="display"/> (e.g. tree children for <see cref="ChildDisplay.Nested"/>).</summary>
    public IReadOnlyList<NodeSnapshot> ChildrenShown(NodeSnapshot node, ChildDisplay display) =>
        Ordered(node, Children(node.NodeId).Where(c => !TypeOf(c).IsArchived && Rule(node.NodeTypeId, c.NodeTypeId)?.ChildDisplay == display));

    /// <summary>The child types that can be created under <paramref name="node"/> with <paramref name="display"/>, and their rules.</summary>
    public IReadOnlyList<ChildChoice> ChildChoices(NodeSnapshot node, ChildDisplay display) =>
        !CanWrite ? [] : [.. Structure.ChildRules
            .Where(r => !r.IsArchived && r.ParentNodeTypeId == node.NodeTypeId && r.ChildDisplay == display && !Type(r.ChildNodeTypeId).IsArchived)
            .Select(r => new ChildChoice(r, Type(r.ChildNodeTypeId)))
            .OrderBy(c => c.Type.SortOrder)];

    /// <summary>
    /// The documents panel under <paramref name="node"/> (F-40): a section for each type with documents to open or one that can be
    /// created. A read-only universe creates nothing, but its documents are still listed.
    /// </summary>
    public IReadOnlyList<DocumentSection> DocumentSections(NodeSnapshot node)
    {
        var choices = ChildChoices(node, ChildDisplay.DocumentsPanel).ToDictionary(c => c.Type.Id);
        var documents = ChildrenShown(node, ChildDisplay.DocumentsPanel);
        return [.. choices.Values.Select(c => c.Type).Concat(documents.Select(TypeOf)).DistinctBy(t => t.Id).OrderBy(t => t.SortOrder)
            .Select(t => new DocumentSection(t, choices.GetValueOrDefault(t.Id), [.. documents.Where(d => d.NodeTypeId == t.Id)]))];
    }

    /// <summary>The view's top-level create buttons ("+ Series", F-11.1), one per top-level type.</summary>
    public IReadOnlyList<ChildChoice> TopLevelChoices(ViewInfo view) =>
        !CanWrite ? [] : [.. TopLevelTypes(view).Where(t => !t.IsArchived && Rule(Root.NodeTypeId, t.Id) is { IsArchived: false }).Select(t => new ChildChoice(Rule(Root.NodeTypeId, t.Id)!, t)).OrderBy(c => c.Type.SortOrder)];

    /// <summary>Whether a new child of <paramref name="nodeTypeId"/> fits under <paramref name="parent"/> (its rule and <c>MaxChildren</c>).</summary>
    public bool HasRoomFor(NodeSnapshot parent, Guid nodeTypeId) =>
        Rule(parent.NodeTypeId, nodeTypeId) is { IsArchived: false } rule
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
        var manual = list.Where(c => OrderingOf(parent, c) == ChildOrdering.Manual).ToList();
        var alphabetical = list.Where(c => OrderingOf(parent, c) == ChildOrdering.Alphabetical)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.NodeId);
        // By date: ISO text compares in date order (compared in C#, A.13 rule 3); a node with no date goes after the dated ones.
        var dated = list.Where(c => OrderingOf(parent, c) == ChildOrdering.ByDate)
            .OrderBy(c => c.Start.Length == 0).ThenBy(c => c.Start, DateOrder).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.NodeId);
        return [.. manual, .. alphabetical, .. dated];
    }

    /// <summary>ISO 8601 dates of different precision in time order: the common part decides, then the shorter (less precise) first.</summary>
    private static readonly IComparer<string> DateOrder = Comparer<string>.Create((a, b) =>
        PartialDate.IsAfter(a, b) ? 1 : PartialDate.IsAfter(b, a) ? -1 : a.Length.CompareTo(b.Length));

    private bool IsSelfOrdered(NodeSnapshot parent, NodeSnapshot child) => OrderingOf(parent, child) != ChildOrdering.Manual;

    private ChildOrdering OrderingOf(NodeSnapshot parent, NodeSnapshot child) =>
        Rule(parent.NodeTypeId, child.NodeTypeId)?.Ordering ?? ChildOrdering.Manual;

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
        if (!CanWrite || node.ParentNodeId is not { } oldParentId || IsSelfOrAncestor(node.NodeId, newParent.NodeId))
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

        if (rule.IsArchived || !HasRoomFor(newParent, node.NodeTypeId))
        {
            return false;
        }

        var oldParent = Node(oldParentId)!;
        return Rule(oldParent.NodeTypeId, node.NodeTypeId) is not { MinChildren: > 0, IsArchived: false } oldRule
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

        // Children ordered by name or date have no place to choose: next to a sibling under the same parent changes nothing
        // (so it's no move at all), and under another parent it means "into" that parent.
        if (IsSelfOrdered(parent, node))
        {
            return node.ParentNodeId == parentId ? null : new NodeMove(node, parentId, NodePosition.Last);
        }

        // Next to a sibling ordered by name or date, the order shown follows that, so a place among the keys means nothing either.
        if (IsSelfOrdered(parent, target))
        {
            return node.ParentNodeId == parentId ? null : new NodeMove(node, parentId, NodePosition.Last);
        }

        var place = position == DropPosition.Before ? NodePosition.Before(target.NodeId) : NodePosition.After(target.NodeId);
        return new NodeMove(node, parentId, place);
    }

    /// <summary>
    /// Why a drop next to <paramref name="target"/> did nothing, when the reason is the parent's ordering: children ordered by date or by
    /// name have no place to choose, so the message says what decides where the node sits. Null when the drop is fine or refused for
    /// another reason (shown red while hovering, F-13.3).
    /// </summary>
    public string? DropRefusal(NodeSnapshot node, NodeSnapshot target, DropPosition position)
    {
        if (position == DropPosition.Into || node.NodeId == target.NodeId || node.ParentNodeId != target.ParentNodeId
            || target.ParentNodeId is not { } parentId || Node(parentId) is not { } parent || !CanWrite)
        {
            return null;
        }

        var ordering = IsSelfOrdered(parent, node) ? OrderingOf(parent, node) : OrderingOf(parent, target);
        return ordering switch
        {
            ChildOrdering.ByDate => node.Start.Length == 0
                ? $"{TypeOf(node).PluralName} here are ordered by date, and {node.Name} has none, so it comes last. Give it a date to place it."
                : $"{TypeOf(node).PluralName} here are ordered by date. Change the date of {node.Name} to move it.",
            ChildOrdering.Alphabetical => $"{TypeOf(node).PluralName} here are ordered by name, so they can't be placed by hand.",
            _ => null,
        };
    }

    /// <summary>Whether <paramref name="node"/> sits in a list ordered by date but has no date, so it is listed last.</summary>
    public bool IsUndatedInDateOrder(NodeSnapshot node) =>
        node.Start.Length == 0 && node.ParentNodeId is { } parentId && Node(parentId) is { } parent && OrderingOf(parent, node) == ChildOrdering.ByDate;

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

        var referenceType = Structure.ReferenceTypes.FirstOrDefault(t => t.Id == referenceTypeId);
        var rules = LiveReferenceRules.Where(r => r.ReferenceTypeId == referenceTypeId).ToList();
        var targetTypes = rules.Where(r => r.TargetNodeTypeId is not null).Select(r => r.TargetNodeTypeId!.Value).ToHashSet();
        if (referenceType is { IsDirectional: false })
        {
            targetTypes.UnionWith(rules.Where(r => r.SourceNodeTypeId is not null).Select(r => r.SourceNodeTypeId!.Value));
        }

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

        var bothWays = Structure.ReferenceTypes.Any(t => t.Id == referenceTypeId && !t.IsDirectional);
        return FilterReferences.Any(r => r.ReferenceTypeId == referenceTypeId && r.ValidTo is null
            && ((r.SourceNodeId == node.NodeId && selected.Contains(r.TargetNodeId)) || (bothWays && r.TargetNodeId == node.NodeId && selected.Contains(r.SourceNodeId))));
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
            var rules = LiveReferenceRules.Where(r => r.ReferenceTypeId == type.Id && r.SourceNodeTypeId is not null && r.TargetNodeTypeId is not null).ToList();
            if (!type.IsDirectional)
            {
                // One list for both ends: the types at the other end of any rule that has this node's type at either end.
                var others = rules.SelectMany(r => new[] { (From: r.SourceNodeTypeId!.Value, To: r.TargetNodeTypeId!.Value), (From: r.TargetNodeTypeId!.Value, To: r.SourceNodeTypeId!.Value) })
                    .Where(p => p.From == node.NodeTypeId).Select(p => p.To).Distinct().ToList();
                if (others.Count > 0)
                {
                    kinds.Add(new LinkKind(type, IsForward: true, [.. others.Select(Type).OrderBy(t => t.SortOrder)]));
                }

                continue;
            }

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

    // ---- Removed types (A.12 "Decided in Phase 8 planning") ----

    private IReadOnlyList<RemovedNode>? _removed;

    /// <summary>
    /// What the views no longer show because its type was archived: every node of an archived type that isn't inside another one, with
    /// everything below it (a node of a live type under a removed one is unreachable from the views too), in tree order. Nothing is
    /// lost: a removed type's nodes keep their documents, links and history, and are read here.
    /// </summary>
    public IReadOnlyList<RemovedNode> RemovedNodes()
    {
        if (_removed is not null)
        {
            return _removed;
        }

        var found = new List<RemovedNode>();
        void Collect(NodeSnapshot node, int depth, bool inside)
        {
            var removed = TypeOf(node).IsArchived;
            if (removed || inside)
            {
                found.Add(new RemovedNode(node, depth, removed));
            }

            foreach (var child in Ordered(node, Children(node.NodeId)))
            {
                Collect(child, removed || inside ? depth + 1 : 0, removed || inside);
            }
        }

        Collect(Root, 0, inside: false);
        return _removed = found;
    }

    /// <summary>
    /// The live types <paramref name="node"/> can change to where it is (A.4 "Change type"): allowed under its parent with room, able to
    /// hold each child it has (within each rule's maximum, with each minimum already met), and with a document exactly when its own type
    /// has one. The write checks again, and also its links. Empty when read-only.
    /// </summary>
    public IReadOnlyList<NodeTypeInfo> TypesItCanBecome(NodeSnapshot node)
    {
        if (!CanWrite || node.ParentNodeId is not { } parentId || Node(parentId) is not { } parent)
        {
            return [];
        }

        return [.. BecomeCandidates(node).Where(t => CanBecomeUnder(node, t, parent))];
    }

    /// <summary>
    /// The live types <paramref name="node"/> can only become by moving to another parent in the same step: what an administrator's
    /// removal of a type together with the type it sat under leaves behind. Empty when read-only.
    /// </summary>
    public IReadOnlyList<NodeTypeInfo> TypesItCanBecomeElsewhere(NodeSnapshot node)
    {
        if (!CanWrite || node.ParentNodeId is null)
        {
            return [];
        }

        var inPlace = TypesItCanBecome(node).Select(t => t.Id).ToHashSet();
        return [.. BecomeCandidates(node).Where(t => !inPlace.Contains(t.Id) && ParentsFor(node, t).Count > 0)];
    }

    /// <summary>The live nodes <paramref name="node"/> could be moved under as it becomes <paramref name="type"/>.</summary>
    public IReadOnlyList<NodeSnapshot> ParentsFor(NodeSnapshot node, NodeTypeInfo type)
    {
        var below = TreeOrderFrom(node).Select(n => n.NodeId).ToHashSet();
        return [.. TreeOrder().Where(p => !below.Contains(p.NodeId) && !TypeOf(p).IsArchived && !IsInRemoved(p) && CanBecomeUnder(node, type, p))];
    }

    private IEnumerable<NodeTypeInfo> BecomeCandidates(NodeSnapshot node)
    {
        var own = TypeOf(node);
        return Structure.NodeTypes
            .Where(t => !t.IsArchived && t.Id != own.Id && t.Id != Root.NodeTypeId && t.HasDocument == own.HasDocument)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private bool CanBecomeUnder(NodeSnapshot node, NodeTypeInfo type, NodeSnapshot parent)
    {
        if (Rule(parent.NodeTypeId, type.Id) is not { IsArchived: false } rule
            || (rule.MaxChildren is { } max && Children(parent.NodeId).Count(c => c.NodeTypeId == type.Id && c.NodeId != node.NodeId) >= max))
        {
            return false;
        }

        var children = Children(node.NodeId).ToList();
        foreach (var kind in children.GroupBy(c => c.NodeTypeId))
        {
            if (Rule(type.Id, kind.Key) is not { IsArchived: false } childRule || (childRule.MaxChildren is { } most && kind.Count() > most))
            {
                return false;
            }
        }

        return Structure.ChildRules.Where(r => r.ParentNodeTypeId == type.Id && !r.IsArchived && r.MinChildren > 0)
            .All(r => children.Count(c => c.NodeTypeId == r.ChildNodeTypeId) >= r.MinChildren);
    }

    private IEnumerable<NodeSnapshot> TreeOrderFrom(NodeSnapshot start)
    {
        var stack = new Stack<NodeSnapshot>([start]);
        while (stack.TryPop(out var node))
        {
            yield return node;
            foreach (var child in Children(node.NodeId))
            {
                stack.Push(child);
            }
        }
    }

    /// <summary>Whether <paramref name="node"/> or one of its ancestors is of a removed type, so no view shows it (it is on the removed-types page).</summary>
    public bool IsInRemoved(NodeSnapshot node)
    {
        for (NodeSnapshot? n = node; n is not null && n.NodeId != Root.NodeId; n = n.ParentNodeId is { } p ? Node(p) : null)
        {
            if (TypeOf(n).IsArchived)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether any node's type has been removed, so the Tools menu offers the list.</summary>
    public bool HasRemovedNodes => RemovedNodes().Count > 0;

    /// <summary>The documents a node has: its own, if its type has one, and those of its children (a biography, planning documents).</summary>
    public IReadOnlyList<NodeSnapshot> DocumentsOf(NodeSnapshot node) =>
        [.. (IsDocument(node) ? [node] : Enumerable.Empty<NodeSnapshot>()).Concat(Children(node.NodeId).Where(IsDocument))];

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

    // ---- Search (F-60) ----

    /// <summary>
    /// The scope checkboxes of the search page (F-60.1): the node types a search can be limited to, grouped under the view that lists
    /// them, in the structure's order. It's built from the structure, not from names, so a universe with its own types gets its own
    /// checkboxes. The universe's root type isn't offered (a universe has no children to search for), and neither is a type that only
    /// ever appears as a documents-panel document (a planning document): those count for their owner's type (see <c>SearchRequest</c>),
    /// so "Series" finds a series' planning documents. Types in no view's tree go in a last group with no title.
    /// </summary>
    public IReadOnlyList<SearchScopeGroup> SearchScope()
    {
        var panelOnly = Structure.NodeTypes
            .Where(t => Structure.ChildRules.Any(r => r.ChildNodeTypeId == t.Id)
                        && Structure.ChildRules.Where(r => r.ChildNodeTypeId == t.Id).All(r => r.ChildDisplay == ChildDisplay.DocumentsPanel))
            .Select(t => t.Id).ToHashSet();
        var offered = Structure.NodeTypes.Where(t => !t.IsArchived && t.Id != Root.NodeTypeId && !panelOnly.Contains(t.Id)).ToList();

        var groups = new List<SearchScopeGroup>();
        foreach (var view in Views)
        {
            var types = offered.Where(t => ViewOfType(t.Id)?.Id == view.Id).OrderBy(t => t.SortOrder).ToList();
            if (types.Count > 0)
            {
                groups.Add(new SearchScopeGroup(view.Name, types));
            }
        }

        var grouped = groups.SelectMany(g => g.Types).Select(t => t.Id).ToHashSet();
        var rest = offered.Where(t => !grouped.Contains(t.Id)).OrderBy(t => t.SortOrder).ToList();
        if (rest.Count > 0)
        {
            groups.Add(new SearchScopeGroup(null, rest));
        }

        return groups;
    }

    /// <summary>
    /// Where a search hit sits (F-60.2), from the top: the view that lists it ("Text Library", "Scratchpad"), then each ancestor with
    /// its type ("Series Stormlight", "Book The Way of Kings", ...), ending at the hit's parent: the hit itself is the result's title.
    /// A planning document or Story Text therefore ends at its owner. Each step links to where it is listed (the view for the first).
    /// Empty for a node that isn't in the live tree (a deleted one); a node in no view starts at its first ancestor.
    /// </summary>
    public IReadOnlyList<SearchPathStep> SearchPath(Guid nodeId)
    {
        if (Node(nodeId) is not { } node)
        {
            return [];
        }

        var steps = new List<SearchPathStep>();
        if (ViewOf(node) is { } view)
        {
            steps.Add(new SearchPathStep(null, view.Name, DocumentUrls.View(Universe.Id, view.Key)));
        }

        steps.AddRange(Ancestors(node).Select(a => new SearchPathStep(TypeOf(a).Name, a.Name, ViewOf(a) is null ? null : NodeUrl(a))));
        return steps;
    }

    /// <summary>
    /// Where a deleted node was (F-91), in the same steps as <see cref="SearchPath"/>, but ending at its parent, which is a step too:
    /// the view, then the parent's ancestors and the parent. A node that was at the top level is just "in" its view. If the parent
    /// is deleted too (it isn't in the live tree) only the view is known.
    /// </summary>
    public IReadOnlyList<SearchPathStep> WhereDeletedFrom(Guid nodeTypeId, Guid? parentNodeId)
    {
        var parent = parentNodeId is { } id ? Node(id) : null;
        var atTop = parentNodeId is null || parentNodeId == Root.NodeId;
        var view = atTop || parent is null ? ViewOfType(nodeTypeId) : ViewOf(parent);
        var steps = new List<SearchPathStep>();
        if (view is not null)
        {
            steps.Add(new SearchPathStep(null, view.Name, DocumentUrls.View(Universe.Id, view.Key)));
        }

        if (!atTop && parent is not null)
        {
            steps.AddRange(Ancestors(parent).Append(parent).Select(a => new SearchPathStep(TypeOf(a).Name, a.Name, ViewOf(a) is null ? null : NodeUrl(a))));
        }

        return steps;
    }

    /// <summary>The view that lists a node type: its own, or that of the first type above it that has one (a scene is listed with its series).</summary>
    private ViewInfo? ViewOfType(Guid nodeTypeId, HashSet<Guid>? seen = null)
    {
        if (Type(nodeTypeId).ViewId is { } viewId)
        {
            return Structure.Views.FirstOrDefault(v => v.Id == viewId);
        }

        seen ??= [];
        if (!seen.Add(nodeTypeId))
        {
            return null;
        }

        foreach (var rule in Structure.ChildRules.Where(r => r.ChildNodeTypeId == nodeTypeId && r.ParentNodeTypeId != Root.NodeTypeId))
        {
            if (ViewOfType(rule.ParentNodeTypeId, seen) is { } view)
            {
                return view;
            }
        }

        return null;
    }

    /// <summary>
    /// Where a live node is listed: its view with the node selected (and the sub-tab of a tabbed view). The universe's home when
    /// the node's type is in no view (a document is opened from its owner, not listed).
    /// </summary>
    public string NodeUrl(NodeSnapshot node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var view = ViewOf(node);
        return view is null
            ? $"universe/{Universe.Id:D}"
            : DocumentUrls.Node(Universe.Id, view.Key, node.NodeId, view.Kind == ViewKind.TabbedLists ? TypeOf(node).Key : null);
    }

    // ---- Documents, quick open and cross-references (F-40, F-48, F-50, F-51) ----

    /// <summary>Whether <paramref name="node"/> has a document (its type says so, A.2 <c>HasDocument</c>).</summary>
    public bool IsDocument(NodeSnapshot node) => TypeOf(node).HasDocument;

    /// <summary>
    /// The document that a tree row's ✏ and the side panel's "Write" open: the node itself when its type is a document
    /// (its own page, such as a Journal Entry), otherwise its one Edit-button child (Story Text). Null when neither.
    /// </summary>
    public NodeSnapshot? WriteTarget(NodeSnapshot node) =>
        IsDocument(node) ? node : ChildrenShown(node, ChildDisplay.EditButton) is [var write, ..] ? write : null;

    /// <summary>
    /// How a node is named in pickers and Quick Open (F-48.2): a document as "&lt;owner type&gt; &lt;owner name&gt; - &lt;document name&gt;"
    /// ("Series Stormlight - Outline"), anything else as "&lt;type&gt; &lt;name&gt;" ("Person Ada").
    /// </summary>
    public string DisplayName(NodeSnapshot node)
    {
        if (IsDocument(node) && node.ParentNodeId is { } parentId && Node(parentId) is { } owner)
        {
            return $"{TypeOf(owner).Name} {owner.Name} - {node.Name}";
        }

        return $"{TypeOf(node).Name} {node.Name}";
    }

    /// <summary>Every live document in the universe, in tree order: what Quick Open searches (F-48.1).</summary>
    public IReadOnlyList<NodeSnapshot> Documents() => [.. TreeOrder().Where(IsDocument)];

    /// <summary>
    /// The nodes whose display name (<see cref="DisplayName"/>) contains every word of <paramref name="text"/>, ignoring
    /// case: names that start with the text first, then the rest in tree order. <paramref name="max"/> of them are
    /// returned with the total, for "Showing first 10 of 42 matches" (F-104.1). With no text, the first ones.
    /// </summary>
    public (IReadOnlyList<NodeSnapshot> Matches, int Total) Search(string? text, IEnumerable<NodeSnapshot> among, int max)
    {
        ArgumentNullException.ThrowIfNull(among);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = new List<(NodeSnapshot Node, bool StartsWith)>();
        foreach (var node in among)
        {
            var name = DisplayName(node);
            if (words.All(w => name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            {
                found.Add((node, words.Length > 0 && name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase)));
            }
        }

        // OrderBy is stable, so each group stays in the order the nodes came in.
        var ordered = found.OrderByDescending(f => f.StartsWith).Select(f => f.Node).ToList();
        return ([.. ordered.Take(max)], ordered.Count);
    }

    /// <summary>
    /// The reference type a document's cross-references use (F-50): the one with a rule from the document's type (or any
    /// type) to any type, such as TRWEdit3 Classic's <c>crossReference</c>. Null if the structure has none, so the document
    /// can't reference anything.
    /// </summary>
    public ReferenceTypeInfo? DocumentReferenceType(NodeSnapshot document)
    {
        foreach (var type in Structure.ReferenceTypes.Where(t => !t.IsArchived))
        {
            if (LiveReferenceRules.Any(r => r.ReferenceTypeId == type.Id && r.TargetNodeTypeId is null
                && (r.SourceNodeTypeId is null || r.SourceNodeTypeId == document.NodeTypeId)))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>The nodes <paramref name="document"/> may reference (F-50.3, F-51.1): every live node but the universe's root and the document itself.</summary>
    public IReadOnlyList<NodeSnapshot> ReferenceTargets(NodeSnapshot document) =>
        [.. TreeOrder().Where(n => n.NodeId != Root.NodeId && n.NodeId != document.NodeId)];

    /// <summary>
    /// The types Quick add offers (F-25.2): the top-level types of the structure's tabbed-list views (TRWEdit3 Classic's
    /// People, Places, Items, Events, Factions and Concepts), in view and type order, that the root still has room for.
    /// </summary>
    public IReadOnlyList<NodeTypeInfo> QuickAddTypes() =>
        [.. Views.Where(v => v.Kind == ViewKind.TabbedLists)
            .SelectMany(v => TopLevelChoices(v).Where(c => HasRoomFor(Root, c.Type.Id)).Select(c => c.Type))];

    /// <summary>
    /// Whether a live node of <paramref name="nodeTypeId"/> directly under the root already has this name, ignoring
    /// case: Quick add refuses a duplicate within a type (F-25.3).
    /// </summary>
    public bool HasTopLevelName(Guid nodeTypeId, string name) =>
        Children(Root.NodeId).Any(n => n.NodeTypeId == nodeTypeId && string.Equals(n.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The page's breadcrumb for a document (UI layout decisions, "Document page"): its ancestors from the top level
    /// down, each with the view and node that open it in the list (null for a node no list shows).
    /// </summary>
    public IReadOnlyList<Crumb> Breadcrumb(NodeSnapshot document) =>
        [.. Ancestors(document).Select(a => new Crumb(a, TypeOf(a).Name, ViewOf(a)))];

    // ---- Colors (A.7, F-70, F-71) ----

    /// <summary>A palette slot's color as CSS; black if the slot is missing.</summary>
    public string PaletteCss(int slot) => Colors.Css(slot);

    /// <summary>The palette as the tag icon and picker take it.</summary>
    public TagColors Colors => _colors ??= new TagColors(Palette);

    private TagColors? _colors;

    /// <summary>The row tint for a tag (F-71): its background color, see-through; none for slot 0 ("no highlight").</summary>
    public string? TintCss(Tag tag) => Colors.Tint(tag);
}

/// <summary>A child type that can be created under a parent, with the rule that allows it.</summary>
/// <summary>Why a universe is read-only for the user: they can only view it, or it is protected and this isn't a release build.</summary>
public sealed record ReadOnlyReason(ReadOnlyKind Kind, string Message);

/// <summary>The reasons (W-03.1, F-05.5, F-108.4).</summary>
public enum ReadOnlyKind
{
    /// <summary>A past state of the universe, shown by the time-travel view: nothing in it can be changed.</summary>
    AsOf,

    /// <summary>The user's role is Viewer: only an owner or manager can change that.</summary>
    ViewerRole,

    /// <summary>A protected universe in a Beta or Dev build, until the user unlocks it for the session.</summary>
    ProtectedInTestBuild,
}

/// <summary>One type's part of the documents panel; <paramref name="Create"/> is its button, when one is offered.</summary>
public sealed record DocumentSection(NodeTypeInfo Type, ChildChoice? Create, IReadOnlyList<NodeSnapshot> Documents);

public sealed record ChildChoice(ChildRuleInfo Rule, NodeTypeInfo Type)
{
    /// <summary>The button's text: the rule's label ("Create Series below"), else "+ Series".</summary>
    public string Label => string.IsNullOrWhiteSpace(Rule.CreateLabel) ? $"+ {Type.Name}" : Rule.CreateLabel!;
}

/// <summary>One step of a document's breadcrumb: the node, its type's name, and the view that lists it.</summary>
public sealed record Crumb(NodeSnapshot Node, string TypeName, ViewInfo? View);

/// <summary>A move the user asked for: the node, its new parent and its place there.</summary>
public sealed record NodeMove(NodeSnapshot Node, Guid NewParentId, NodePosition Position);

/// <summary>Where a dragged node lands relative to the row it's dropped on (F-13).</summary>
public enum DropPosition
{
    Before,
    Into,
    After,
}

/// <summary>A node the views no longer show (<see cref="UniverseModel.RemovedNodes"/>): its depth below the removed node it hangs from, and whether its own type was removed.</summary>
public sealed record RemovedNode(NodeSnapshot Node, int Depth, bool TypeRemoved);

/// <summary>A kind of link a node can have (F-24): a reference type, its direction from the node, and the types at the other end.</summary>
public sealed record LinkKind(ReferenceTypeInfo ReferenceType, bool IsForward, IReadOnlyList<NodeTypeInfo> OtherTypes)
{
    /// <summary>Identifies the kind across model reloads (the record itself holds a list, so it compares by reference).</summary>
    public string Key => $"{ReferenceType.Id:N}:{(!ReferenceType.IsDirectional ? "both" : IsForward ? "out" : "in")}";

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

/// <summary>One group of search scope checkboxes (F-60.1): a view's name (null for the types in no view) and the node types in it.</summary>
public sealed record SearchScopeGroup(string? Title, IReadOnlyList<NodeTypeInfo> Types);

/// <summary>One step of where a search hit sits (<see cref="UniverseModel.SearchPath"/>): a view (no type) or an ancestor, and where it is listed (null if nowhere).</summary>
public sealed record SearchPathStep(string? TypeName, string Name, string? Url);
