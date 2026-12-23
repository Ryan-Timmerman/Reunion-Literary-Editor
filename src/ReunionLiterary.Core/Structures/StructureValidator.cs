using System.Text.RegularExpressions;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Structures;

public enum IssueSeverity
{
    /// <summary>The structure can't be used.</summary>
    Error,
    /// <summary>Allowed, but probably a mistake (e.g. a setting with no effect).</summary>
    Warning,
}

/// <summary>One problem found in a structure. <see cref="Code"/> is stable, for tests and UI; <see cref="Message"/> is for people.</summary>
public sealed record StructureIssue(IssueSeverity Severity, string Code, string Message);

public sealed record StructureValidationResult(IReadOnlyList<StructureIssue> Issues)
{
    public bool IsValid => !Issues.Any(i => i.Severity == IssueSeverity.Error);
    public IEnumerable<StructureIssue> Errors => Issues.Where(i => i.Severity == IssueSeverity.Error);
    public IEnumerable<StructureIssue> Warnings => Issues.Where(i => i.Severity == IssueSeverity.Warning);
}

/// <summary>
/// The A.12 validation rules, run on every template save, before creating a universe, and on admin
/// structure edits. Rule numbers in the comments match A.12.
/// </summary>
public static partial class StructureValidator
{
    /// <summary>Issue codes.</summary>
    public static class Codes
    {
        public const string RootCount = "root-count";
        public const string RootHasView = "root-has-view";
        public const string RootIsChild = "root-is-child";
        public const string DuplicateKey = "duplicate-key";
        public const string DuplicateSystemKey = "duplicate-system-key";
        public const string UnknownKey = "unknown-key";
        public const string DuplicateRule = "duplicate-rule";
        public const string Unreachable = "unreachable";
        public const string TopLevelNotUnderRoot = "top-level-not-under-root";
        public const string EditButtonRule = "edit-button-rule";
        public const string MinMax = "min-max";
        public const string OrderByDateWithoutDates = "order-by-date-without-dates";
        public const string AutoCreateCycle = "auto-create-cycle";
        public const string AutoCreateSize = "auto-create-size";
        public const string NestedWithoutTree = "nested-without-tree";
        public const string MissingText = "missing-text";
        public const string BadText = "bad-text";
        public const string LabelsDiffer = "labels-differ";
        public const string BadColor = "bad-color";
        public const string Palette = "palette";
        public const string Version = "definition-version";
        public const string BadSetting = "bad-setting";
    }

    public static StructureValidationResult Validate(UniverseStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var issues = new List<StructureIssue>();
        void Error(string code, string message) => issues.Add(new(IssueSeverity.Error, code, message));
        void Warning(string code, string message) => issues.Add(new(IssueSeverity.Warning, code, message));

        if (structure.DefinitionVersion != UniverseStructure.CurrentDefinitionVersion)
        {
            Error(Codes.Version, $"Definition version {structure.DefinitionVersion} isn't supported (expected {UniverseStructure.CurrentDefinitionVersion}).");
        }

        // Rule 2: keys unique within their lists.
        CheckUnique(structure.Views.Select(v => v.Key), "view", Error);
        CheckUnique(structure.NodeTypes.Select(t => t.Key), "node type", Error);
        CheckUnique(structure.ReferenceTypes.Select(r => r.Key), "reference type", Error);
        CheckUniqueSystemKeys(structure.NodeTypes.Select(t => t.SystemKey), "node type", Error);
        CheckUniqueSystemKeys(structure.ReferenceTypes.Select(r => r.SystemKey), "reference type", Error);

        var views = structure.Views.GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First());
        var types = structure.NodeTypes.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());
        var referenceTypes = structure.ReferenceTypes.Select(r => r.Key).ToHashSet();

        CheckText(structure, Error);
        CheckColors(structure, Error);

        // Rule 1: exactly one root type; it has no view and is never a child.
        var roots = structure.NodeTypes.Where(t => t.SystemKey == UniverseStructure.UniverseSystemKey).ToList();
        if (roots.Count != 1)
        {
            Error(Codes.RootCount, $"There must be exactly one node type with system key '{UniverseStructure.UniverseSystemKey}'; found {roots.Count}.");
        }

        var root = roots.Count == 1 ? roots[0] : null;
        if (root is not null)
        {
            if (root.ViewKey is not null)
            {
                Error(Codes.RootHasView, $"The root type '{root.Key}' can't belong to a view.");
            }

            if (structure.ChildRules.Any(r => r.ChildKey == root.Key))
            {
                Error(Codes.RootIsChild, $"The root type '{root.Key}' can't be a child of another type.");
            }
        }

        // Rule 2: every key reference resolves.
        foreach (var type in structure.NodeTypes.Where(t => t.ViewKey is not null && !views.ContainsKey(t.ViewKey)))
        {
            Error(Codes.UnknownKey, $"Node type '{type.Key}' refers to unknown view '{type.ViewKey}'.");
        }

        foreach (var view in structure.Views.Where(v => v.FilterReferenceTypeKey is not null && !referenceTypes.Contains(v.FilterReferenceTypeKey)))
        {
            // Rule 7.
            Error(Codes.UnknownKey, $"View '{view.Key}' filters by unknown reference type '{view.FilterReferenceTypeKey}'.");
        }

        foreach (var rule in structure.ChildRules)
        {
            if (!types.ContainsKey(rule.ParentKey))
            {
                Error(Codes.UnknownKey, $"A child rule refers to unknown parent type '{rule.ParentKey}'.");
            }

            if (!types.ContainsKey(rule.ChildKey))
            {
                Error(Codes.UnknownKey, $"A child rule refers to unknown child type '{rule.ChildKey}'.");
            }
        }

        foreach (var pair in structure.ChildRules.GroupBy(r => (r.ParentKey, r.ChildKey)).Where(g => g.Count() > 1))
        {
            Error(Codes.DuplicateRule, $"There is more than one child rule for '{pair.Key.ParentKey}' → '{pair.Key.ChildKey}'.");
        }

        foreach (var rule in structure.ReferenceRules)
        {
            if (!referenceTypes.Contains(rule.ReferenceTypeKey))
            {
                Error(Codes.UnknownKey, $"A reference rule refers to unknown reference type '{rule.ReferenceTypeKey}'.");
            }

            foreach (var key in new[] { rule.SourceTypeKey, rule.TargetTypeKey })
            {
                if (key is not null && !types.ContainsKey(key))
                {
                    Error(Codes.UnknownKey, $"A '{rule.ReferenceTypeKey}' reference rule refers to unknown node type '{key}'.");
                }
            }
        }

        // Rule 3: every node type is reachable: some chain of child rules leads to it from the root. (A type that may only sit under
        // itself, or under another type nothing leads to, has a rule but can never be made.)
        if (root is not null)
        {
            var reachable = new HashSet<string> { root.Key };
            var queue = new Queue<string>([root.Key]);
            while (queue.TryDequeue(out var parentKey))
            {
                foreach (var rule in structure.ChildRules.Where(r => r.ParentKey == parentKey && reachable.Add(r.ChildKey)))
                {
                    queue.Enqueue(rule.ChildKey);
                }
            }

            foreach (var type in structure.NodeTypes.Where(t => t != root && !reachable.Contains(t.Key)))
            {
                Error(Codes.Unreachable, $"Node type '{type.Key}' can never be created: no chain of child rules leads to it from the root.");
            }
        }

        // A type with a view appears at the top level, as a child of the root, so the root must allow it.
        if (root is not null)
        {
            foreach (var type in structure.NodeTypes.Where(t => t.ViewKey is not null && t != root))
            {
                if (!structure.ChildRules.Any(r => r.ParentKey == root.Key && r.ChildKey == type.Key))
                {
                    Error(Codes.TopLevelNotUnderRoot, $"Node type '{type.Key}' has a view, so it needs a child rule under the root type '{root.Key}'.");
                }
            }
        }

        // Rule 4: min/max, and EditButton rules.
        foreach (var rule in structure.ChildRules)
        {
            var name = $"'{rule.ParentKey}' → '{rule.ChildKey}'";
            if (rule.Min < 0 || (rule.Max is { } max && (max < 1 || rule.Min > max)))
            {
                Error(Codes.MinMax, $"Child rule {name} needs 0 <= min <= max and max >= 1 (min {rule.Min}, max {rule.Max?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unlimited"}).");
            }

            if (rule.Ordering == ChildOrdering.ByDate && types.TryGetValue(rule.ChildKey, out var dated) && dated.DateMode == NodeDateMode.None)
            {
                Error(Codes.OrderByDateWithoutDates, $"Child rule {name} orders by date, so '{rule.ChildKey}' must have dates.");
            }

            if (rule.ChildDisplay == ChildDisplay.EditButton)
            {
                if (rule.Max != 1)
                {
                    Error(Codes.EditButtonRule, $"Child rule {name} uses the Edit button, so its max must be 1.");
                }

                if (types.TryGetValue(rule.ChildKey, out var child) && !child.HasDocument)
                {
                    Error(Codes.EditButtonRule, $"Child rule {name} uses the Edit button, so '{rule.ChildKey}' must have a document.");
                }
            }
        }

        // Rule 5: no auto-create cycles.
        CheckAutoCreateCycles(structure, Error);
        CheckAutoCreateSize(structure, Error);

        // Rule 6: Nested rules only have an effect in Tree views.
        CheckNestedRules(structure, root, views, Warning);

        if (structure.TagPalette.Count != Tags.Tag.SlotCount)
        {
            Error(Codes.Palette, $"The tag palette needs exactly {Tags.Tag.SlotCount} colors; found {structure.TagPalette.Count}.");
        }

        // Setting defaults must have the right type (A.9).
        foreach (var (key, value) in structure.Settings)
        {
            if (!UniverseSettingKeys.TryValidate(key, value, out var settingError))
            {
                Error(Codes.BadSetting, settingError!);
            }
        }

        return new StructureValidationResult(issues);
    }

    private static void CheckUnique(IEnumerable<string> keys, string what, Action<string, string> error)
    {
        foreach (var key in keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key))
        {
            error(Codes.DuplicateKey, $"More than one {what} has the key '{key}'.");
        }
    }

    private static void CheckUniqueSystemKeys(IEnumerable<string?> keys, string what, Action<string, string> error)
    {
        foreach (var key in keys.OfType<string>().GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key))
        {
            error(Codes.DuplicateSystemKey, $"More than one {what} has the system key '{key}'.");
        }
    }

    private static void CheckText(UniverseStructure s, Action<string, string> error)
    {
        void Require(string? value, string what)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                error(Codes.MissingText, $"{what} is empty.");
            }
            else if (!StorableText.IsStorable(value))
            {
                error(Codes.BadText, $"{what} contains an invisible character that can't be saved. Type it again.");
            }
        }

        foreach (var v in s.Views)
        {
            Require(v.Key, "A view key");
            Require(v.Name, $"The name of view '{v.Key}'");
        }

        foreach (var t in s.NodeTypes)
        {
            Require(t.Key, "A node type key");
            Require(t.Name, $"The name of node type '{t.Key}'");
            Require(t.PluralName, $"The plural name of node type '{t.Key}'");
            if (t.SystemKey != UniverseStructure.UniverseSystemKey)
            {
                Require(t.DefaultNewName, $"The default new name of node type '{t.Key}'");
            }
        }

        foreach (var r in s.ReferenceTypes)
        {
            Require(r.Key, "A reference type key");
            Require(r.Name, $"The name of reference type '{r.Key}'");
            Require(r.ForwardLabel, $"The forward label of reference type '{r.Key}'");
            Require(r.ReverseLabel, $"The reverse label of reference type '{r.Key}'");
            if (!r.IsDirectional && r.ReverseLabel != r.ForwardLabel)
            {
                error(Codes.LabelsDiffer, $"Reference type '{r.Key}' reads the same from both ends, so its two labels must match.");
            }
        }
    }

    private static void CheckColors(UniverseStructure s, Action<string, string> error)
    {
        void Check(string? color, string what, bool allowAlpha)
        {
            if (color is not null && !(allowAlpha ? ColorRegex() : RgbRegex()).IsMatch(color))
            {
                error(Codes.BadColor, $"{what} has an invalid color '{color}' (expected #RRGGBB{(allowAlpha ? " or #AARRGGBB" : "")}).");
            }
        }

        foreach (var t in s.NodeTypes)
        {
            Check(t.ColorHex, $"Node type '{t.Key}'", allowAlpha: true);
        }

        foreach (var r in s.ChildRules)
        {
            Check(r.ColorHex, $"Child rule '{r.ParentKey}' → '{r.ChildKey}'", allowAlpha: true);
        }

        foreach (var r in s.ReferenceTypes)
        {
            Check(r.ColorHex, $"Reference type '{r.Key}'", allowAlpha: true);
        }

        for (var i = 0; i < s.TagPalette.Count; i++)
        {
            Check(s.TagPalette[i], $"Tag palette slot {i}", allowAlpha: false);
        }
    }

    /// <summary>The most nodes one new node may bring with it through automatic child creation.</summary>
    public const int MaxAutoCreated = 1000;

    // A minimum of 5,000,000 passes every other check, and creating one such node would build them all in memory. The cycle check has
    // run first; this counts what one new node of each type brings along (itself and everything its rules create), and stops at the limit.
    private static void CheckAutoCreateSize(UniverseStructure s, Action<string, string> error)
    {
        var edges = s.ChildRules.Where(r => r.AutoCreate && r.Min > 0).GroupBy(r => r.ParentKey)
            .ToDictionary(g => g.Key, g => g.ToList());
        var memo = new Dictionary<string, long>();
        var onPath = new HashSet<string>();

        long Count(string key)
        {
            if (memo.TryGetValue(key, out var known))
            {
                return known;
            }

            if (!onPath.Add(key))
            {
                return 1; // a cycle, reported by its own check
            }

            var total = 1L;
            foreach (var rule in edges.GetValueOrDefault(key) ?? [])
            {
                total = Math.Min(total + (long)rule.Min * Count(rule.ChildKey), long.MaxValue / 4);
            }

            onPath.Remove(key);
            return memo[key] = total;
        }

        foreach (var type in s.NodeTypes)
        {
            if (Count(type.Key) > MaxAutoCreated)
            {
                error(Codes.AutoCreateSize, $"Creating one '{type.Key}' would create more than {MaxAutoCreated} nodes through automatic child creation.");
            }
        }
    }

    // Follow rules that create children automatically (autoCreate with min > 0) and report any path
    // that returns to a type already on it: creating such a node would create children forever.
    private static void CheckAutoCreateCycles(UniverseStructure s, Action<string, string> error)
    {
        var edges = s.ChildRules
            .Where(r => r.AutoCreate && r.Min > 0)
            .GroupBy(r => r.ParentKey)
            .ToDictionary(g => g.Key, g => g.Select(r => r.ChildKey).ToList());

        var done = new HashSet<string>();
        var reported = new HashSet<string>();
        var path = new List<string>();

        void Visit(string key)
        {
            var index = path.IndexOf(key);
            if (index >= 0)
            {
                var cycle = string.Join(" → ", path.Skip(index).Append(key));
                if (reported.Add(string.Join("|", path.Skip(index).Order(StringComparer.Ordinal))))
                {
                    error(Codes.AutoCreateCycle, $"Automatic child creation loops forever: {cycle}.");
                }

                return;
            }

            if (!done.Add(key))
            {
                return;
            }

            path.Add(key);
            foreach (var child in edges.GetValueOrDefault(key) ?? [])
            {
                Visit(child);
            }

            path.RemoveAt(path.Count - 1);
        }

        foreach (var key in edges.Keys)
        {
            Visit(key);
        }
    }

    // The views a type can appear in: its own view if it has one, otherwise the views of the parents
    // it is nested under. A Nested rule under a parent that appears in no Tree view has no effect.
    private static void CheckNestedRules(
        UniverseStructure s, NodeTypeDefinition? root, Dictionary<string, ViewDefinition> views, Action<string, string> warning)
    {
        var nestedParents = s.ChildRules
            .Where(r => r.ChildDisplay == ChildDisplay.Nested && r.ParentKey != root?.Key)
            .GroupBy(r => r.ChildKey)
            .ToDictionary(g => g.Key, g => g.Select(r => r.ParentKey).ToList());
        var types = s.NodeTypes.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());

        // Walked outwards from the types that have a view, until nothing changes: nesting loops need no special case, and the order of
        // the rules can't matter.
        var viewed = new HashSet<string>(StringComparer.Ordinal);
        var inTree = new Stack<string>();
        foreach (var type in types.Values)
        {
            if (type.ViewKey is not null && views.TryGetValue(type.ViewKey, out var view))
            {
                viewed.Add(type.Key);
                if (view.Kind == ViewKind.Tree)
                {
                    inTree.Push(type.Key);
                }
            }
        }

        var nestedChildren = nestedParents.SelectMany(p => p.Value.Select(parent => (Parent: parent, Child: p.Key)))
            .ToLookup(p => p.Parent, p => p.Child);
        var shownInTree = new HashSet<string>(inTree, StringComparer.Ordinal);
        while (inTree.TryPop(out var parent))
        {
            // A type with a view of its own appears there, whatever it is nested under.
            foreach (var child in nestedChildren[parent].Where(c => !viewed.Contains(c)))
            {
                if (shownInTree.Add(child))
                {
                    inTree.Push(child);
                }
            }
        }

        foreach (var rule in s.ChildRules.Where(r => r.ChildDisplay == ChildDisplay.Nested && r.ParentKey != root?.Key))
        {
            if (!shownInTree.Contains(rule.ParentKey))
            {
                warning(Codes.NestedWithoutTree,
                    $"Child rule '{rule.ParentKey}' → '{rule.ChildKey}' nests children, but '{rule.ParentKey}' isn't shown in a Tree view, so it has no effect.");
            }
        }
    }

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex ColorRegex();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex RgbRegex();
}
