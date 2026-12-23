using System.Globalization;
using Microsoft.Data.Sqlite;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Core.Time;

namespace ReunionLiterary.Importer.Legacy;

/// <summary>
/// Opens a TRWEdit3 file and reads its v3 tables (Appendix B). The file is untrusted (W-07.8): it's
/// copied to a new temporary folder and opened read-only there, so the original is never touched
/// and nothing the file contains can write next to it. The copy is deleted on dispose.
/// </summary>
public sealed class LegacyFile : IDisposable
{
    /// <summary>Schema versions this importer understands (W-07.3).</summary>
    public static IReadOnlyList<string> SupportedVersions { get; } = ["3.1.4"];

    private static readonly byte[] s_sqliteHeader = "SQLite format 3\0"u8.ToArray();

    private static readonly string[] s_timeFormats =
    [
        "yyyy-MM-dd HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];

    private readonly string _folder;
    private readonly SqliteConnection _connection;

    private LegacyFile(string folder, SqliteConnection connection, bool isEncrypted)
    {
        _folder = folder;
        _connection = connection;
        IsEncrypted = isEncrypted;
    }

    public bool IsEncrypted { get; }

    /// <summary>
    /// Opens <paramref name="path"/>. An encrypted file (SQLCipher 4, as TRWEdit3 wrote them, W-07.4)
    /// needs its <paramref name="password"/>; it's used only to open this copy.
    /// </summary>
    /// <exception cref="ImportException">The file is missing, isn't a TRWEdit3 file, or the password is missing or wrong.</exception>
    public static LegacyFile Open(string path, string? password)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            throw new ImportException($"The file {path} doesn't exist.");
        }

        var isEncrypted = !HasPlainHeader(path);
        if (isEncrypted && string.IsNullOrEmpty(password))
        {
            throw new ImportException("The file is encrypted (or isn't a SQLite database). Give its password.");
        }

        var folder = Path.Combine(Path.GetTempPath(), "reunion-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var copy = Path.Combine(folder, "source.trw3");
            File.Copy(path, copy);
            File.SetAttributes(copy, FileAttributes.ReadOnly);
            var connection = Connect(copy, isEncrypted ? password : null);
            return new LegacyFile(folder, connection, isEncrypted);
        }
        catch
        {
            DeleteFolder(folder);
            throw;
        }
    }

    /// <summary>Whether an existing file has no plain SQLite header, so opening it needs a password.</summary>
    public static bool NeedsPassword(string path) => File.Exists(path) && !HasPlainHeader(path);

    private static bool HasPlainHeader(string path)
    {
        Span<byte> header = stackalloc byte[16];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header.SequenceEqual(s_sqliteHeader);
    }

    private static SqliteConnection Connect(string copy, string? password)
    {
        // immutable=1: the copy never changes, so SQLite needs no lock or -shm file, even for a file left in WAL mode.
        var builder = new SqliteConnectionStringBuilder { Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        builder.DataSource = new Uri(copy).AbsoluteUri + "?immutable=1";
        if (password is not null)
        {
            // SQLite3MC defaults to another cipher; TRWEdit3 used SQLCipher 4's defaults. Microsoft.Data.Sqlite
            // reads the file while opening, before any PRAGMA could run, so the cipher goes in the URI (Phase 0).
            builder.DataSource += "&cipher=sqlcipher&legacy=4";
            builder.Password = password;
        }

        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            using var check = connection.CreateCommand();
            check.CommandText = "SELECT count(*) FROM sqlite_master";
            check.ExecuteScalar();
            return connection;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            connection.Dispose();
            throw new ImportException(password is null
                ? "The file isn't a SQLite database."
                : "The password is wrong, or the file isn't a TRWEdit3 file.", ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Reads every table the importer uses (B.3), after checking the schema version (W-07.3).</summary>
    public LegacyUniverse Read()
    {
        var tables = Strings("SELECT name FROM sqlite_master WHERE type = 'table'").ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tables.Contains("DocumentNodes") && !tables.Contains("series"))
        {
            throw new ImportException("This file uses TRWEdit's experimental v4 layout, which the importer doesn't read (Appendix C).");
        }

        if (!tables.Contains("dbInfo"))
        {
            throw new ImportException("This isn't a TRWEdit3 file: it has no dbInfo table.");
        }

        var dbInfo = Pairs("SELECT keyName, keyValue FROM dbInfo");
        var version = dbInfo.GetValueOrDefault("version") ?? "";
        if (!SupportedVersions.Contains(version))
        {
            throw new ImportException($"The file's schema version is '{version}'; the importer reads {string.Join(", ", SupportedVersions)}.");
        }

        return new LegacyUniverse(
            version,
            IsEncrypted,
            dbInfo,
            Pairs("SELECT tag, value FROM appStyles"),
            ReadObjects(),
            ReadDocMaps(),
            ReadDocuments(),
            ReadVersionTags(),
            ReadCrossReferences(),
            ReadConceptBookLinks(),
            (int)(long)Scalar("SELECT count(*) FROM docAutoSave")!);
    }

    private List<LegacyObjectRow> ReadObjects()
    {
        var rows = new List<LegacyObjectRow>();
        foreach (var table in Enum.GetValues<LegacyTable>())
        {
            var name = TableName(table);
            var parent = table switch
            {
                LegacyTable.Books => "seriesId",
                LegacyTable.Chapters => "booksId",
                LegacyTable.Scenes => "chaptersId",
                _ => "NULL",
            };
            var conceptType = table == LegacyTable.Concepts ? "conceptType" : "0";
            var sql = $"SELECT id, {name}Id, {parent}, name, \"desc\", tag, sort, editTime, active, {conceptType} FROM {name} ORDER BY id";
            rows.AddRange(Query(sql, r => new LegacyObjectRow(
                table, r.GetInt64(0), r.GetInt64(1), NullableInt64(r, 2), Text(r, 3), Text(r, 4), (int)Int64(r, 5), Int64(r, 6), Time(r, 7), Int64(r, 8) != 0, (int)Int64(r, 9))));
        }

        return rows;
    }

    private List<LegacyDocMapRow> ReadDocMaps()
    {
        var rows = new List<LegacyDocMapRow>();
        foreach (var owner in Enum.GetValues<LegacyTable>())
        {
            var name = TableName(owner);
            var sql = $"SELECT id, {name}Id, documentsId, purpose, docName, sort, editTime, active FROM {name}DocMap ORDER BY id";
            rows.AddRange(Query(sql, r => new LegacyDocMapRow(
                owner, r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), (int)Int64(r, 3), Text(r, 4), Int64(r, 5), Time(r, 6), Int64(r, 7) != 0)));
        }

        return rows;
    }

    // The HTML lives only in the FTS5 table, whose rowid is documents.id (B.3).
    private List<LegacyDocumentRow> ReadDocuments() => Query(
        "SELECT d.id, d.documentsId, d.editTime, s.document FROM documents d LEFT JOIN document_search s ON s.rowid = d.id ORDER BY d.id",
        r => new LegacyDocumentRow(r.GetInt64(0), r.GetInt64(1), Time(r, 2), Text(r, 3)));

    private List<LegacyVersionTagRow> ReadVersionTags() => Query(
        "SELECT id, documentsId, text, editTime, active FROM docVersionTags ORDER BY id",
        r => new LegacyVersionTagRow(r.GetInt64(0), r.GetInt64(1), Text(r, 2), Time(r, 3), Int64(r, 4) != 0));

    private List<LegacyConceptBookLinkRow> ReadConceptBookLinks() => Query(
        "SELECT id, conceptsId, booksId, editTime, active FROM conceptBookLink ORDER BY id",
        r => new LegacyConceptBookLinkRow(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), Time(r, 3), Int64(r, 4) != 0));

    /// <summary>Each row names exactly one target: an object's logical ID, or a document's <c>documentsId</c> (B.3).</summary>
    private List<LegacyCrossReferenceRow> ReadCrossReferences()
    {
        var tables = Enum.GetValues<LegacyTable>();
        var columns = string.Join(", ", tables.Select(t => $"{TableName(t)}Id, {TableName(t)}DocMapDocumentID"));
        return Query($"SELECT id, documentsId, editTime, active, {columns} FROM crossReferences ORDER BY id", r =>
        {
            var targets = new List<LegacyTarget>();
            for (var i = 0; i < tables.Length; i++)
            {
                if (NullableInt64(r, 4 + (2 * i)) is { } objectId)
                {
                    targets.Add(new LegacyTarget(tables[i], objectId, IsDocument: false));
                }

                if (NullableInt64(r, 5 + (2 * i)) is { } documentsId)
                {
                    targets.Add(new LegacyTarget(tables[i], documentsId, IsDocument: true));
                }
            }

            return new LegacyCrossReferenceRow(r.GetInt64(0), r.GetInt64(1), targets.Count == 1 ? targets[0] : null, Time(r, 2), Int64(r, 3) != 0);
        });
    }

    internal static string TableName(LegacyTable table) => table switch
    {
        LegacyTable.Series => "series",
        LegacyTable.Books => "books",
        LegacyTable.Chapters => "chapters",
        LegacyTable.Scenes => "scenes",
        LegacyTable.Concepts => "concepts",
        LegacyTable.Scratchpads => "scratchpads",
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    /// <summary>Parses TRWEdit3's <c>editTime</c> text (UTC, written from <c>DateTime.UtcNow</c>), truncated to microseconds.</summary>
    internal static DateTime ParseTime(string text) =>
        DateTime.TryParseExact(text.Trim(), s_timeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? UtcTime.Truncate(time)
            : throw new ImportException($"The time '{text}' isn't in a format the importer knows.");

    private static DateTime Time(SqliteDataReader r, int i) => r.IsDBNull(i)
        ? throw new ImportException("A row has no editTime.")
        : ParseTime(r.GetString(i));

    // A stray NUL is dropped: SQLite held it, PostgreSQL can't, and it was never visible.
    private static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : StorableText.Clean(r.GetString(i));

    private static long Int64(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);

    private static long? NullableInt64(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private List<string> Strings(string sql) => Query(sql, r => r.GetString(0));

    private Dictionary<string, string> Pairs(string sql)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in Query(sql, r => (Text(r, 0), Text(r, 1))))
        {
            pairs[key] = value;
        }

        return pairs;
    }

    private object? Scalar(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public void Dispose()
    {
        _connection.Dispose();
        DeleteFolder(_folder);
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary copy is harmless; the OS cleans the temp folder.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}

/// <summary>An import problem to show the user as is: the file, the password, or the version.</summary>
public sealed class ImportException : Exception
{
    public ImportException(string message)
        : base(message)
    {
    }

    public ImportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ImportException()
    {
    }
}
