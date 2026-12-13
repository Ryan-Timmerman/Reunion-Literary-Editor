using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Data.Tests.Infrastructure;

/// <summary>Compares structures regardless of list order.</summary>
public static class StructureComparison
{
    /// <summary>The structure as JSON, with every list sorted by key, so equal structures give equal strings.</summary>
    public static string Normalize(UniverseStructure s) => StructureJson.Serialize(s with
    {
        Views = [.. s.Views.OrderBy(v => v.Key, StringComparer.Ordinal)],
        NodeTypes = [.. s.NodeTypes.OrderBy(t => t.Key, StringComparer.Ordinal)],
        ChildRules = [.. s.ChildRules.OrderBy(r => r.ParentKey, StringComparer.Ordinal).ThenBy(r => r.ChildKey, StringComparer.Ordinal)],
        ReferenceTypes = [.. s.ReferenceTypes.OrderBy(r => r.Key, StringComparer.Ordinal)],
        ReferenceRules = [.. s.ReferenceRules
            .OrderBy(r => r.ReferenceTypeKey, StringComparer.Ordinal)
            .ThenBy(r => r.SourceTypeKey, StringComparer.Ordinal)
            .ThenBy(r => r.TargetTypeKey, StringComparer.Ordinal)],
        Settings = new SortedDictionary<string, string>(s.Settings.ToDictionary(), StringComparer.Ordinal),
    });
}
