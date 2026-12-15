using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Manuscripts;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Reads what an export needs (F-17, F-46): the manuscript under a book, as it is or as it was. It only gathers; the structure of the
/// manuscript, its typography and its files are made in <c>ReunionLiterary.Core</c> and <c>ReunionLiterary.Export</c>. Viewers may
/// export what they may read.
/// </summary>
public sealed class ExportService(
    DataServiceDependencies deps, SnapshotService snapshots, DocumentService documents, UniverseService universes, SettingsService settings)
    : DataServiceBase(deps)
{
    /// <summary>
    /// The manuscript under <paramref name="nodeId"/> at <paramref name="at"/> (null for now), titled with the node's name and
    /// signed with the universe's <c>ManuscriptAuthorName</c> setting. The node's type must have the
    /// <see cref="ManuscriptRole.Manuscript"/> role (F-17.1), or <see cref="DataErrorCode.Invalid"/>; a node that isn't there at that
    /// time is <see cref="DataErrorCode.NotFound"/>.
    /// </summary>
    public async Task<Manuscript> BuildManuscriptAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default)
    {
        var root = await snapshots.GetNodeAsync(nodeId, at, ct).ConfigureAwait(false);
        if (root is null || root.IsDeleted)
        {
            throw NotFound("node", nodeId);
        }

        var structure = await universes.GetStructureRowsAsync(root.UniverseId, ct).ConfigureAwait(false);
        var roles = structure.NodeTypes.ToDictionary(t => t.Id, t => t.ManuscriptRole);
        if (roles[root.NodeTypeId] != ManuscriptRole.Manuscript)
        {
            throw new DataException(DataErrorCode.Invalid, $"“{root.Name}” isn't something that can be exported as a manuscript.");
        }

        var tree = await snapshots.GetSubtreeAsync(nodeId, at, ct).ConfigureAwait(false);
        var textNodes = tree.Where(t => roles[t.Node.NodeTypeId] == ManuscriptRole.Text).Select(t => t.Node.NodeId).ToList();
        var texts = await documents.GetManyAsync(root.UniverseId, textNodes, at, ct).ConfigureAwait(false);
        var values = await settings.GetSettingsAsync(root.UniverseId, at, ct).ConfigureAwait(false);

        var sources = tree.Select(t =>
        {
            var role = roles[t.Node.NodeTypeId];
            var text = role == ManuscriptRole.Text ? texts.GetValueOrDefault(t.Node.NodeId) : null;
            return new ManuscriptSource(t.Node.NodeId, t.Node.ParentNodeId, t.Node.Name, role, text?.ContentHtml ?? "", text?.WordCount ?? 0);
        }).ToList();
        return ManuscriptBuilder.Build(nodeId, root.Name, values.GetValueOrDefault(UniverseSettingKeys.ManuscriptAuthorName, ""), sources);
    }

    /// <summary>Whether the node's type has the <see cref="ManuscriptRole.Manuscript"/> role, so an Export button belongs on it (F-17.1).</summary>
    public async Task<bool> CanExportManuscriptAsync(Guid nodeId, CancellationToken ct = default)
    {
        var root = await snapshots.GetNodeAsync(nodeId, null, ct).ConfigureAwait(false);
        if (root is null)
        {
            return false;
        }

        var structure = await universes.GetStructureRowsAsync(root.UniverseId, ct).ConfigureAwait(false);
        return structure.NodeTypes.Any(t => t.Id == root.NodeTypeId && t.ManuscriptRole == ManuscriptRole.Manuscript);
    }
}
