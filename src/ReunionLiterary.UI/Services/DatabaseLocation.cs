namespace ReunionLiterary.UI.Services;

/// <summary>
/// Where the app's data is, shown on the dashboard: the SQLite file of a local app, or the server database.
/// Never includes a password.
/// </summary>
/// <param name="Kind">"SQLite file" or "PostgreSQL".</param>
/// <param name="Where">The file's full path, or the server and database name.</param>
public sealed record DatabaseLocation(string Kind, string Where)
{
    /// <summary>A SQLite database file.</summary>
    public static DatabaseLocation SqliteFile(string path) => new("SQLite file", Path.GetFullPath(path));
}
