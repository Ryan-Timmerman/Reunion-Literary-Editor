using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>A universe's node types and child rules, loaded once per write to check the A.4 rules.</summary>
internal sealed class UniverseRules
{
    private readonly Dictionary<(Guid Parent, Guid Child), NodeTypeChildRule> _rules;

    private UniverseRules(IEnumerable<NodeType> types, IEnumerable<NodeTypeChildRule> rules)
    {
        Types = types.ToDictionary(t => t.Id);
        _rules = rules.ToDictionary(r => (r.ParentNodeTypeId, r.ChildNodeTypeId));
    }

    public IReadOnlyDictionary<Guid, NodeType> Types { get; }

    public static async Task<UniverseRules> LoadAsync(ReunionDbContext db, Guid universeId, CancellationToken ct)
    {
        var types = await db.NodeTypes.AsNoTracking().Where(t => t.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var rules = await db.NodeTypeChildRules.AsNoTracking().Where(r => r.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        return new UniverseRules(types, rules);
    }

    /// <summary>Rules for rows that aren't saved yet (a universe being created).</summary>
    public static UniverseRules From(IEnumerable<NodeType> types, IEnumerable<NodeTypeChildRule> rules) => new(types, rules);

    public NodeType Type(Guid id) =>
        Types.TryGetValue(id, out var type) ? type : throw new DataException(DataErrorCode.NotFound, $"The node type {id} isn't in this universe.");

    /// <summary>The live rule for this pair; null if there is none or it is archived (A.12), because an archived rule allows nothing new.</summary>
    public NodeTypeChildRule? Rule(Guid parentTypeId, Guid childTypeId) =>
        _rules.GetValueOrDefault((parentTypeId, childTypeId)) is { IsArchived: false } rule ? rule : null;

    /// <summary>The rule allowing <paramref name="childTypeId"/> under <paramref name="parentTypeId"/>, or <see cref="DataErrorCode.ChildNotAllowed"/>.</summary>
    public NodeTypeChildRule RequireRule(Guid parentTypeId, Guid childTypeId) =>
        Rule(parentTypeId, childTypeId) ?? throw new DataException(
            DataErrorCode.ChildNotAllowed,
            $"A {Type(childTypeId).Name} can't be placed under a {Type(parentTypeId).Name}.");

    /// <summary>The live rules of what a node of this type may hold.</summary>
    public IEnumerable<NodeTypeChildRule> RulesOf(Guid parentTypeId) => _rules.Values.Where(r => !r.IsArchived && r.ParentNodeTypeId == parentTypeId);

    /// <summary>Rules that create children automatically under a new node of this type (A.4 "Create node").</summary>
    public IEnumerable<NodeTypeChildRule> AutoCreateRules(Guid parentTypeId) =>
        _rules.Values.Where(r => !r.IsArchived && r.ParentNodeTypeId == parentTypeId && r.AutoCreate && r.MinChildren > 0)
            .OrderBy(r => Type(r.ChildNodeTypeId).SortOrder);
}

/// <summary>Turns a <see cref="UniverseStructure"/> into configuration rows and back (A.12).</summary>
internal static class StructureRows
{
    public sealed record Rows(
        IReadOnlyList<UniverseView> Views,
        IReadOnlyList<NodeType> NodeTypes,
        IReadOnlyList<NodeTypeChildRule> ChildRules,
        IReadOnlyList<ReferenceType> ReferenceTypes,
        IReadOnlyList<ReferenceTypeRule> ReferenceRules)
    {
        public NodeType RootType => NodeTypes.Single(t => t.SystemKey == UniverseStructure.UniverseSystemKey);
    }

    /// <summary>Rows for a new universe, with fresh IDs; keys are mapped to them (A.12).</summary>
    public static Rows Materialize(UniverseStructure structure, Guid universeId, Func<Guid> newId)
    {
        var referenceTypes = structure.ReferenceTypes.Select(d => new ReferenceType
        {
            Id = newId(),
            UniverseId = universeId,
            Key = d.Key,
            SystemKey = d.SystemKey,
            Name = d.Name,
            ForwardLabel = d.ForwardLabel,
            ReverseLabel = d.ReverseLabel,
            IsDirectional = d.IsDirectional,
            IsTimed = d.IsTimed,
            ColorHex = d.ColorHex,
            Icon = d.Icon,
        }).ToList();
        var referenceTypeIds = referenceTypes.ToDictionary(r => r.Key, r => r.Id);

        var views = structure.Views.Select(d => new UniverseView
        {
            Id = newId(),
            UniverseId = universeId,
            Key = d.Key,
            Name = d.Name,
            Icon = d.Icon,
            SortOrder = d.SortOrder,
            Kind = d.Kind,
            FilterReferenceTypeId = d.FilterReferenceTypeKey is { } k ? referenceTypeIds[k] : null,
        }).ToList();
        var viewIds = views.ToDictionary(v => v.Key, v => v.Id);

        var nodeTypes = structure.NodeTypes.Select(d => new NodeType
        {
            Id = newId(),
            UniverseId = universeId,
            Key = d.Key,
            SystemKey = d.SystemKey,
            IsSystem = d.IsSystem,
            Name = d.Name,
            PluralName = d.PluralName,
            DefaultNewName = d.DefaultNewName,
            HasDocument = d.HasDocument,
            DateMode = d.DateMode,
            ViewId = d.ViewKey is { } k ? viewIds[k] : null,
            SortOrder = d.SortOrder,
            ColorHex = d.ColorHex ?? "",
            Icon = d.Icon,
            DefaultTagShape = (int)d.DefaultTag.Shape,
            DefaultTagFill = d.DefaultTag.Fill,
            DefaultTagStroke = d.DefaultTag.Stroke,
            DefaultTagBackground = d.DefaultTag.Background,
            ManuscriptRole = d.ManuscriptRole,
        }).ToList();
        var typeIds = nodeTypes.ToDictionary(t => t.Key, t => t.Id);

        var childRules = structure.ChildRules.Select(d => new NodeTypeChildRule
        {
            Id = newId(),
            UniverseId = universeId,
            ParentNodeTypeId = typeIds[d.ParentKey],
            ChildNodeTypeId = typeIds[d.ChildKey],
            MinChildren = d.Min,
            MaxChildren = d.Max,
            AutoCreate = d.AutoCreate,
            ChildrenOrdering = d.Ordering,
            ChildDisplay = d.ChildDisplay,
            CreateLabel = d.CreateLabel,
            ColorHex = d.ColorHex,
            Icon = d.Icon,
        }).ToList();

        var referenceRules = structure.ReferenceRules.Select(d => new ReferenceTypeRule
        {
            Id = newId(),
            UniverseId = universeId,
            ReferenceTypeId = referenceTypeIds[d.ReferenceTypeKey],
            SourceNodeTypeId = d.SourceTypeKey is { } s ? typeIds[s] : null,
            TargetNodeTypeId = d.TargetTypeKey is { } t ? typeIds[t] : null,
        }).ToList();

        return new Rows(views, nodeTypes, childRules, referenceTypes, referenceRules);
    }

    /// <summary>
    /// A universe's structure as a <see cref="UniverseStructure"/>, for copying it or saving it as a
    /// template. Archived views, types and rules are left out, with every rule that mentions an archived type. Lists are
    /// in a fixed order (sort order, then key), not necessarily the original template's order.
    /// </summary>
    public static UniverseStructure ToStructure(Rows rows, IReadOnlyList<string> palette, IReadOnlyDictionary<string, string> settings)
    {
        var views = rows.Views.Where(v => !v.IsArchived).ToList();
        var types = rows.NodeTypes.Where(t => !t.IsArchived).ToList();
        var referenceTypes = rows.ReferenceTypes.Where(r => !r.IsArchived).ToList();
        var viewKeys = views.ToDictionary(v => v.Id, v => v.Key);
        var typeKeys = types.ToDictionary(t => t.Id, t => t.Key);
        var referenceKeys = referenceTypes.ToDictionary(r => r.Id, r => r.Key);

        return new UniverseStructure
        {
            Views = [.. views.OrderBy(v => v.SortOrder).ThenBy(v => v.Key, StringComparer.Ordinal).Select(v => new ViewDefinition
            {
                Key = v.Key,
                Name = v.Name,
                Icon = v.Icon,
                SortOrder = v.SortOrder,
                Kind = v.Kind,
                FilterReferenceTypeKey = v.FilterReferenceTypeId is { } f ? referenceKeys.GetValueOrDefault(f) : null,
            })],
            NodeTypes = [.. types.OrderBy(t => t.SortOrder).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => new NodeTypeDefinition
            {
                Key = t.Key,
                SystemKey = t.SystemKey,
                IsSystem = t.IsSystem,
                Name = t.Name,
                PluralName = t.PluralName,
                DefaultNewName = t.DefaultNewName,
                HasDocument = t.HasDocument,
                DateMode = t.DateMode,
                ViewKey = t.ViewId is { } v ? viewKeys.GetValueOrDefault(v) : null,
                SortOrder = t.SortOrder,
                ColorHex = t.ColorHex.Length == 0 ? null : t.ColorHex,
                Icon = t.Icon,
                DefaultTag = new Core.Tags.Tag((Core.Tags.TagShape)t.DefaultTagShape, t.DefaultTagFill, t.DefaultTagStroke, t.DefaultTagBackground),
                ManuscriptRole = t.ManuscriptRole,
            })],
            ChildRules = [.. rows.ChildRules
                .Where(r => !r.IsArchived && typeKeys.ContainsKey(r.ParentNodeTypeId) && typeKeys.ContainsKey(r.ChildNodeTypeId))
                .Select(r => new ChildRuleDefinition
                {
                    ParentKey = typeKeys[r.ParentNodeTypeId],
                    ChildKey = typeKeys[r.ChildNodeTypeId],
                    Min = r.MinChildren,
                    Max = r.MaxChildren,
                    AutoCreate = r.AutoCreate,
                    Ordering = r.ChildrenOrdering,
                    ChildDisplay = r.ChildDisplay,
                    CreateLabel = r.CreateLabel,
                    ColorHex = r.ColorHex,
                    Icon = r.Icon,
                })
                .OrderBy(r => r.ParentKey, StringComparer.Ordinal).ThenBy(r => r.ChildKey, StringComparer.Ordinal)],
            ReferenceTypes = [.. referenceTypes.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new ReferenceTypeDefinition
            {
                Key = r.Key,
                SystemKey = r.SystemKey,
                Name = r.Name,
                ForwardLabel = r.ForwardLabel,
                ReverseLabel = r.ReverseLabel,
                IsDirectional = r.IsDirectional,
                IsTimed = r.IsTimed,
                ColorHex = r.ColorHex,
                Icon = r.Icon,
            })],
            ReferenceRules = [.. rows.ReferenceRules
                .Where(r => !r.IsArchived && referenceKeys.ContainsKey(r.ReferenceTypeId)
                    && (r.SourceNodeTypeId is not { } s || typeKeys.ContainsKey(s))
                    && (r.TargetNodeTypeId is not { } t || typeKeys.ContainsKey(t)))
                .Select(r => new ReferenceRuleDefinition
                {
                    ReferenceTypeKey = referenceKeys[r.ReferenceTypeId],
                    SourceTypeKey = r.SourceNodeTypeId is { } s ? typeKeys[s] : null,
                    TargetTypeKey = r.TargetNodeTypeId is { } t ? typeKeys[t] : null,
                })
                .OrderBy(r => r.ReferenceTypeKey, StringComparer.Ordinal)
                .ThenBy(r => r.SourceTypeKey, StringComparer.Ordinal)
                .ThenBy(r => r.TargetTypeKey, StringComparer.Ordinal)],
            TagPalette = palette,
            Settings = settings,
        };
    }

    /// <summary>The configuration rows of an existing universe.</summary>
    public static async Task<Rows> LoadAsync(ReunionDbContext db, Guid universeId, CancellationToken ct)
    {
        var views = await db.UniverseViews.AsNoTracking().Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var types = await db.NodeTypes.AsNoTracking().Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var childRules = await db.NodeTypeChildRules.AsNoTracking().Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var referenceTypes = await db.ReferenceTypes.AsNoTracking().Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var referenceRules = await db.ReferenceTypeRules.AsNoTracking().Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        return new Rows(views, types, childRules, referenceTypes, referenceRules);
    }
}
