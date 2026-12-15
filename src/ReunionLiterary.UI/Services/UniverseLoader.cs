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
    public Task<UniverseModel> LoadAsync(Guid universeId, CancellationToken ct = default) => LoadAsync(universeId, at: null, ct);

    /// <summary>
    /// The universe as it was at <paramref name="at"/> (UTC; F-108), or as it is now when null. The structure is today's (Q-02), the nodes,
    /// colors and filter links are those of that time, and a past state is always read-only.
    /// </summary>
    public async Task<UniverseModel> LoadAsync(Guid universeId, DateTime? at, CancellationToken ct = default)
    {
        var universe = await universes.GetAsync(universeId, ct);
        var structure = await universes.GetStructureRowsAsync(universeId, ct);
        var nodes = await snapshots.GetUniverseNodesAsync(universeId, at, ct);
        var palette = await settings.GetPaletteAsync(universeId, at, ct);

        // The reference types the views filter by (F-23), and those links can show (F-24).
        var filterReferences = new List<ReferenceSnapshot>();
        foreach (var referenceTypeId in structure.Views.Select(v => v.FilterReferenceTypeId).OfType<Guid>().Distinct())
        {
            filterReferences.AddRange(await references.GetOfTypeAsync(universeId, referenceTypeId, at, ct));
        }

        var isProtected = (await settings.GetSettingsAsync(universeId, ct: ct)).GetValueOrDefault(UniverseSettingKeys.IsProtected) == "true";
        var readOnly = at is { } past
            ? new ReadOnlyReason(ReadOnlyKind.AsOf, $"Historical view: {universe.Name} as it was on {Formats.LocalDateTime(past, session.TimeZone)}. Nothing here can be changed.")
            : ReadOnlyFor(universe, isProtected);
        return UniverseModel.Create(universe, structure, nodes, palette, filterReferences, readOnly);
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
