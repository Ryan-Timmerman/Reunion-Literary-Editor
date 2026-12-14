namespace ReunionLiterary.Data.Access;

/// <summary>
/// Told after a transaction that changed anyone's access has committed (W-03.8), so open sessions of a user who lost
/// access can close their editors. One per process, shared by every circuit. Raised outside the transaction.
/// </summary>
public sealed class AccessEvents
{
    /// <summary>Raised with the changes, after the commit.</summary>
    public event Action<IReadOnlyList<AccessChange>>? Changed;

    /// <summary>Tells listeners. Does nothing for an empty list.</summary>
    public void Raise(IReadOnlyList<AccessChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0 || Changed is null)
        {
            return;
        }

        // One at a time: a listener that throws (a circuit that is closing) must not undo the committed change for the caller
        // or stop the other circuits from being told.
        foreach (var listener in Changed.GetInvocationList().Cast<Action<IReadOnlyList<AccessChange>>>())
        {
#pragma warning disable CA1031 // A failing listener belongs to a circuit that is going away; the others and the writer carry on.
            try
            {
                listener(changes);
            }
            catch (Exception)
            {
                // Nothing to do: the listener's circuit is gone, or will check its access again at its next read.
            }
#pragma warning restore CA1031
        }
    }
}
