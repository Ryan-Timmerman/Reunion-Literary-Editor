namespace ReunionLiterary.UI.Services;

/// <summary>Who has a document open, and whether they have unsaved changes in it.</summary>
public sealed record PresenceEntry(Guid UserId, string Name, bool IsEditing, bool IsYou);

/// <summary>
/// Who is viewing or editing a document (W-04.3, W-05): kept in memory, one per server process, shared by every circuit. It only
/// informs: the real guard against two editors is the optimistic save (W-04.1). A server restart forgets it, and every open page
/// joins again when it next loads. The local apps have one user and one window, so it has nothing to show there.
/// </summary>
public sealed class PresenceService
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, List<Visit>> _byDocument = [];

    /// <summary>Raised with the document's node ID when someone arrives, leaves or starts or stops editing.</summary>
    public event Action<Guid>? Changed;

    /// <summary>Joins a document. Dispose the result when the page closes.</summary>
    public PresenceHandle Join(Guid nodeId, Guid userId, string name)
    {
        var visit = new Visit(nodeId, userId, name);
        lock (_lock)
        {
            if (!_byDocument.TryGetValue(nodeId, out var visits))
            {
                _byDocument[nodeId] = visits = [];
            }

            visits.Add(visit);
        }

        Changed?.Invoke(nodeId);
        return new PresenceHandle(this, visit);
    }

    /// <summary>The others at a document: other people, and the same person in another window (<see cref="PresenceEntry.IsYou"/>).</summary>
    public IReadOnlyList<PresenceEntry> Others(Guid nodeId, PresenceHandle? me)
    {
        lock (_lock)
        {
            if (!_byDocument.TryGetValue(nodeId, out var visits))
            {
                return [];
            }

            return [.. visits
                .Where(v => v != me?.Visit)
                .Select(v => new PresenceEntry(v.UserId, v.Name, v.IsEditing, v.UserId == me?.Visit.UserId))
                .OrderByDescending(e => e.IsEditing).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    private void SetEditing(Visit visit, bool editing)
    {
        lock (_lock)
        {
            if (visit.IsEditing == editing)
            {
                return;
            }

            visit.IsEditing = editing;
        }

        Changed?.Invoke(visit.NodeId);
    }

    private void Leave(Visit visit)
    {
        lock (_lock)
        {
            if (!_byDocument.TryGetValue(visit.NodeId, out var visits) || !visits.Remove(visit))
            {
                return;
            }

            if (visits.Count == 0)
            {
                _byDocument.Remove(visit.NodeId);
            }
        }

        Changed?.Invoke(visit.NodeId);
    }

    internal sealed class Visit(Guid nodeId, Guid userId, string name)
    {
        public Guid NodeId { get; } = nodeId;

        public Guid UserId { get; } = userId;

        public string Name { get; } = name;

        public bool IsEditing { get; set; }
    }

    /// <summary>One page's presence at a document.</summary>
    public sealed class PresenceHandle : IDisposable
    {
        private readonly PresenceService _owner;

        internal PresenceHandle(PresenceService owner, Visit visit)
        {
            _owner = owner;
            Visit = visit;
        }

        internal Visit Visit { get; }

        /// <summary>Says whether this page has unsaved changes (so others see "is editing").</summary>
        public void SetEditing(bool editing) => _owner.SetEditing(Visit, editing);

        public void Dispose() => _owner.Leave(Visit);
    }
}
