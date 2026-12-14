using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Services;

/// <summary>Reads everything a universe's views need, through the data services, and builds a <see cref="UniverseModel"/>.</summary>
public sealed class UniverseLoader(
    UniverseService universes, SnapshotService snapshots, SettingsService settings, ReferenceService references)
{
    public async Task<UniverseModel> LoadAsync(Guid universeId, CancellationToken ct = default)
    {
        var universe = await universes.GetAsync(universeId, ct);
        var structure = await universes.GetStructureRowsAsync(universeId, ct);
        var nodes = await snapshots.GetUniverseNodesAsync(universeId, ct: ct);
        var palette = await settings.GetPaletteAsync(universeId, ct: ct);

        // The reference types the views filter by (F-23), and those links can show (F-24).
        var filterReferences = new List<ReferenceSnapshot>();
        foreach (var referenceTypeId in structure.Views.Select(v => v.FilterReferenceTypeId).OfType<Guid>().Distinct())
        {
            filterReferences.AddRange(await references.GetOfTypeAsync(universeId, referenceTypeId, ct: ct));
        }

        return UniverseModel.Create(universe, structure, nodes, palette, filterReferences);
    }
}
