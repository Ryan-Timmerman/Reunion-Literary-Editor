using ReunionLiterary.Server.Agents;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.Host.Web;

/// <summary>Answers "is a person editing this document?" from presence (W-04.3), so an agent's save waits for them (W-14.5).</summary>
internal sealed class PresenceDocumentCheck(PresenceService presence) : IDocumentPresence
{
    public bool IsBeingEdited(Guid nodeId) => presence.Others(nodeId, null).Any(p => p.IsEditing);
}
