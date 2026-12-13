namespace ReunionLiterary.Data.Services;

/// <summary>
/// Splits long ID lists for <c>list.Contains(…)</c> queries. EF Core sends such a list as one SQL
/// parameter per item on SQLite, and SQLite allows at most 32,766 parameters in a statement, so a
/// large subtree would fail. PostgreSQL gets one array parameter, but chunking costs it little.
/// </summary>
internal static class IdChunks
{
    /// <summary>IDs per statement. A query may use its chunk twice (source or target), so this stays well under the limit.</summary>
    public const int Size = 1000;

    /// <summary>Runs <paramref name="load"/> once per chunk and joins the results.</summary>
    public static async Task<List<T>> LoadAsync<T>(IEnumerable<Guid> ids, Func<Guid[], Task<List<T>>> load)
    {
        var all = new List<T>();
        foreach (var chunk in ids.Chunk(Size))
        {
            all.AddRange(await load(chunk).ConfigureAwait(false));
        }

        return all;
    }

    /// <summary>Runs <paramref name="write"/> once per chunk and adds up the rows it changed.</summary>
    public static async Task<int> WriteAsync(IEnumerable<Guid> ids, Func<Guid[], Task<int>> write)
    {
        var total = 0;
        foreach (var chunk in ids.Chunk(Size))
        {
            total += await write(chunk).ConfigureAwait(false);
        }

        return total;
    }
}
