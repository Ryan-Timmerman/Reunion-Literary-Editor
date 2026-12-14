using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Build;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Services;

/// <summary>Reads everything a universe's views need, through the data services, and builds a <see cref="UniverseModel"/>.</summary>
public sealed class UniverseLoader(
    UniverseService universes, SnapshotService snapshots, SettingsService settings, ReferenceService references,
    InstanceInfo instance, SessionState session)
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

        var isProtected = (await settings.GetSettingsAsync(universeId, ct: ct)).GetValueOrDefault(UniverseSettingKeys.IsProtected) == "true";
        return UniverseModel.Create(universe, structure, nodes, palette, filterReferences, ReadOnlyFor(universe, isProtected));
    }

    /// <summary>The viewer role can't write; a protected universe is read-only in a Beta or Dev build until unlocked (F-05.5).</summary>
    private ReadOnlyReason? ReadOnlyFor(UniverseSummary universe, bool isProtected)
    {
        if (universe.Role < UniverseRole.Editor)
        {
            return new ReadOnlyReason(ReadOnlyKind.ViewerRole, "You can view this universe but not change it. The owner or a manager can give you edit access.");
        }

        if (isProtected && ReleaseChannels.OpensProtectedReadOnly(instance.Channel) && !session.IsUnlocked(universe.Id))
        {
            return new ReadOnlyReason(
                ReadOnlyKind.ProtectedInTestBuild,
                $"{instance.Channel} build: this is a protected production universe, so it is open read-only.");
        }

        return null;
    }
}
