using System.Text;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// A structure in plain words, for a person to agree to (W-14.12): the agent tools and the New universe panel show the same text.
/// </summary>
public static class StructureOutline
{
    public static string Write(UniverseStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);

        var text = new StringBuilder();
        var types = structure.NodeTypes.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());
        var root = structure.NodeTypes.FirstOrDefault(t => t.SystemKey == UniverseStructure.UniverseSystemKey)?.Key;
        var planning = structure.NodeTypes.FirstOrDefault(t => t.SystemKey == "planningDocument")?.Key;
        var children = structure.ChildRules.Where(r => r.ChildKey != planning).ToLookup(r => r.ParentKey);

        // Each type's contents are written once: types may contain themselves, and many shared children would multiply without end.
        var expanded = new HashSet<string>();
        var written = new HashSet<string>();

        void Line(int depth, string line) => text.Append(' ', depth * 2).Append("- ").Append(line).Append('\n');

        void Type(NodeTypeDefinition type, ChildRuleDefinition? rule, int depth, string? parent = null)
        {
            var notes = new List<string>();
            if (type.HasDocument)
            {
                notes.Add("has a page");
            }

            if (type.DateMode != NodeDateMode.None)
            {
                notes.Add(type.DateMode == NodeDateMode.Point ? "dated" : "has a time period");
            }

            if (rule is not null)
            {
                if (rule.ChildDisplay == ChildDisplay.EditButton)
                {
                    notes.Add("opened with the Edit button");
                }
                else if (rule.ChildDisplay == ChildDisplay.DocumentsPanel)
                {
                    notes.Add("in the documents panel");
                }
                else if (rule.ChildDisplay == ChildDisplay.Hidden)
                {
                    notes.Add("hidden");
                }

                if (rule.Max is { } max && parent is not null)
                {
                    notes.Add(max == 1 ? $"only one per {parent}" : $"at most {max} per {parent}");
                }

                if (rule.AutoCreate && rule.Min > 0)
                {
                    notes.Add("created automatically");
                }

                if (rule.Ordering != ChildOrdering.Manual)
                {
                    notes.Add(rule.Ordering == ChildOrdering.Alphabetical ? "sorted by name" : "sorted by date");
                }
            }

            written.Add(type.Key);
            var inside = children[type.Key].ToList();
            var repeated = inside.Count > 0 && !expanded.Add(type.Key);
            if (repeated)
            {
                notes.Add("contents listed elsewhere");
            }

            Line(depth, Clean(type.Name) + (notes.Count == 0 ? "" : $" ({string.Join(", ", notes)})"));
            if (repeated)
            {
                return;
            }

            foreach (var child in inside)
            {
                if (types.TryGetValue(child.ChildKey, out var childType))
                {
                    Type(childType, child, depth + 1, Clean(type.Name));
                }
            }
        }

        text.Append("Tabs:\n");
        foreach (var view in structure.Views.OrderBy(v => v.SortOrder))
        {
            var shown = view.Kind switch { ViewKind.Tree => "tree", ViewKind.TabbedLists => "tabbed lists", _ => "list" };
            Line(0, $"{Clean(view.Name)} ({shown})");
            foreach (var type in structure.NodeTypes.Where(t => t.ViewKey == view.Key).OrderBy(t => t.SortOrder))
            {
                Type(type, root is null ? null : children[root].FirstOrDefault(r => r.ChildKey == type.Key), 1);
            }
        }

        // Every type is accounted for, so nothing is agreed to unseen.
        var rest = structure.NodeTypes.Where(t => t.Key != root && t.Key != planning && !written.Contains(t.Key)).OrderBy(t => t.SortOrder).ToList();
        if (rest.Count > 0)
        {
            text.Append("\nNot in any tab:\n");
            foreach (var type in rest.Where(t => !written.Contains(t.Key)))
            {
                Type(type, root is null ? null : children[root].FirstOrDefault(r => r.ChildKey == type.Key), 0);
            }
        }

        if (planning is not null)
        {
            var owners = structure.ChildRules.Where(r => r.ChildKey == planning)
                .Select(r => r.ParentKey == root ? "the universe" : Name(r.ParentKey)).ToList();
            if (owners.Count > 0)
            {
                text.Append("\nPlanning documents can be added to: ").AppendJoin(", ", owners).Append(".\n");
            }
        }

        var links = structure.ReferenceTypes.Where(t => t.SystemKey != "crossReference").ToList();
        if (links.Count > 0)
        {
            text.Append("\nLinks:\n");
            foreach (var link in links)
            {
                var pairs = structure.ReferenceRules.Where(r => r.ReferenceTypeKey == link.Key)
                    .Select(r => $"{Name(r.SourceTypeKey)} {(link.IsDirectional ? "->" : "<->")} {Name(r.TargetTypeKey)}")
                    .ToList();
                var labels = link.IsDirectional ? $"{Clean(link.ForwardLabel)} / {Clean(link.ReverseLabel)}" : Clean(link.ForwardLabel);
                Line(0, $"{Clean(link.Name)} ({labels}){(link.IsTimed ? ", dated" : "")}: "
                    + (pairs.Count == 0 ? "between any items" : string.Join("; ", pairs)));
            }
        }

        return text.ToString();

        string Name(string? key) =>
            key is null ? "any item" : types.TryGetValue(key, out var type) ? Clean(type.Name) : Clean(key);

        // A name can't start a line of its own.
        static string Clean(string value) => value.ReplaceLineEndings(" ");
    }
}
