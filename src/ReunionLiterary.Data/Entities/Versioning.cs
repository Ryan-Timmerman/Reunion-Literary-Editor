namespace ReunionLiterary.Data.Entities;

/// <summary>
/// A row in a versioned table (A.1): valid over the half-open interval [<see cref="ValidFrom"/>,
/// <see cref="ValidTo"/>); <c>ValidTo = null</c> means current. Rows are never updated except to
/// close them, and never deleted.
/// </summary>
public interface IVersioned
{
    DateTime ValidFrom { get; }
    DateTime? ValidTo { get; }
}

/// <summary>The validity predicates (A.1), written once so every query uses the same SQL.</summary>
public static class VersionedQueries
{
    /// <summary>Rows that are current (<c>ValidTo IS NULL</c>).</summary>
    public static IQueryable<T> Current<T>(this IQueryable<T> rows)
        where T : class, IVersioned =>
        rows.Where(r => r.ValidTo == null);

    /// <summary>Rows visible at <paramref name="at"/>, or current rows when it's null.</summary>
    public static IQueryable<T> AsOf<T>(this IQueryable<T> rows, DateTime? at)
        where T : class, IVersioned
    {
        if (at is not { } t)
        {
            return rows.Current();
        }

        Core.Time.UtcTime.EnsureUtc(t);
        return rows.Where(r => r.ValidFrom <= t && (r.ValidTo == null || r.ValidTo > t));
    }
}
