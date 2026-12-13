using System.Globalization;
using Microsoft.Data.Sqlite;
using ReunionLiterary.Importer.Legacy;

namespace ReunionLiterary.Importer.Tests.Infrastructure;

/// <summary>
/// Builds a small TRWEdit3 file (schema 3.1.4) with the real tables' columns (Appendix B.3), optionally
/// encrypted the way TRWEdit3 encrypted them (SQLCipher 4). Every Add method appends a row, as TRWEdit3
/// did, and returns its row ID. Times are seconds after 2020-01-01 00:00:00 UTC.
/// </summary>
public sealed class LegacyFixture : IDisposable
{
    public static readonly DateTime Epoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const string Schema = """
        CREATE TABLE dbInfo (keyName VARCHAR PRIMARY KEY, keyValue VARCHAR NOT NULL);
        CREATE TABLE appStyles (tag VARCHAR PRIMARY KEY, value VARCHAR NOT NULL);
        CREATE TABLE series (id INTEGER PRIMARY KEY, seriesId INTEGER NOT NULL, name TEXT NOT NULL, desc TEXT NOT NULL, tag INTEGER NOT NULL, sort INTEGER NOT NULL, editTime TEXT NOT NULL, active INTEGER NOT NULL);
        CREATE TABLE books (id INTEGER PRIMARY KEY, booksId INTEGER NOT NULL, parentseriesRow INTEGER NOT NULL, seriesId INTEGER NOT NULL, name TEXT NOT NULL, desc TEXT NOT NULL, tag INTEGER NOT NULL, sort INTEGER NOT NULL, editTime TEXT NOT NULL, active INTEGER NOT NULL);
        CREATE TABLE chapters (id INTEGER PRIMARY KEY, chaptersId INTEGER NOT NULL, parentbooksRow INTEGER NOT NULL, booksId INTEGER NOT NULL, name TEXT NOT NULL, desc TEXT NOT NULL, tag INTEGER NOT NULL, sort INTEGER NOT NULL, editTime TEXT NOT NULL, active INTEGER NOT NULL);
        CREATE TABLE scenes (id INTEGER PRIMARY KEY, scenesId INTEGER NOT NULL, parentchaptersRow INTEGER NOT NULL, chaptersId INTEGER NOT NULL, name TEXT NOT NULL, desc TEXT NOT NULL, tag INTEGER NOT NULL, sort INTEGER NOT NULL, editTime TEXT NOT NULL, active INTEGER NOT NULL);
        CREATE TABLE concepts (id INTEGER PRIMARY KEY, conceptsId INTEGER NOT NULL, name VARCHAR NOT NULL, desc VARCHAR NOT NULL, tag INTEGER NOT NULL, sort INTEGER NOT NULL, conceptType INTEGER NOT NULL, editTime DATETIME NOT NULL, active BOOLEAN NOT NULL);
        CREATE TABLE scratchpads (id INTEGER PRIMARY KEY, scratchpadsId INTEGER NOT NULL, name VARCHAR NOT NULL, tag INTEGER NOT NULL, desc VARCHAR NOT NULL, sort INTEGER NOT NULL, editTime DATETIME NOT NULL, active BOOLEAN NOT NULL);
        CREATE TABLE documents (id INTEGER PRIMARY KEY, documentsId INTEGER NOT NULL, editTime DATETIME NOT NULL);
        CREATE VIRTUAL TABLE document_search USING fts5(document, tokenize=porter);
        CREATE TABLE docVersionTags (id INTEGER PRIMARY KEY, documentsId INTEGER NOT NULL, text VARCHAR NOT NULL, editTime DATETIME NOT NULL, active BOOLEAN NOT NULL);
        CREATE TABLE docAutoSave (parentdocumentsRow INTEGER PRIMARY KEY, documentsId INTEGER NOT NULL, contents VARCHAR NOT NULL, editTime DATETIME NOT NULL);
        CREATE TABLE conceptBookLink (id INTEGER PRIMARY KEY, parentbooksRow INTEGER NOT NULL, booksId INTEGER NOT NULL, parentconceptsRow INTEGER NOT NULL, conceptsId INTEGER NOT NULL, editTime DATETIME NOT NULL, active BOOLEAN NOT NULL);
        CREATE TABLE crossReferences (id INTEGER PRIMARY KEY, documentsId INTEGER NOT NULL,
            seriesRowID INTEGER, seriesId INTEGER, booksRowID INTEGER, booksId INTEGER, chaptersRowID INTEGER, chaptersId INTEGER,
            scenesRowID INTEGER, scenesId INTEGER, conceptsRowID INTEGER, conceptsId INTEGER, scratchpadsRowID INTEGER, scratchpadsId INTEGER,
            seriesDocMapId INTEGER, seriesDocMapDocumentID INTEGER, booksDocMapId INTEGER, booksDocMapDocumentID INTEGER,
            chaptersDocMapId INTEGER, chaptersDocMapDocumentID INTEGER, scenesDocMapId INTEGER, scenesDocMapDocumentID INTEGER,
            conceptsDocMapId INTEGER, conceptsDocMapDocumentID INTEGER, scratchpadsDocMapId INTEGER, scratchpadsDocMapDocumentID INTEGER,
            editTime DATETIME NOT NULL, active BOOLEAN NOT NULL);
        """;

    private readonly string _folder;
    private readonly SqliteConnection _connection;

    public LegacyFixture(string? password = null, string version = "3.1.4", bool beCareful = false)
    {
        _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reunion-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        Path = System.IO.Path.Combine(_folder, "Fixture Universe.trw3");
        Password = password;

        var builder = new SqliteConnectionStringBuilder { Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        if (password is null)
        {
            builder.DataSource = Path;
        }
        else
        {
            // SQLCipher 4 settings, as TRWEdit3 wrote encrypted files.
            builder.DataSource = new Uri(Path).AbsoluteUri + "?cipher=sqlcipher&legacy=4";
            builder.Password = password;
        }

        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();
        Execute(Schema);
        foreach (var owner in Enum.GetValues<LegacyTable>().Select(TableName))
        {
            Execute($"CREATE TABLE {owner}DocMap (id INTEGER PRIMARY KEY, parent{owner}Row INTEGER NOT NULL, {owner}Id INTEGER NOT NULL, parentdocumentsRow INTEGER NOT NULL, documentsId INTEGER NOT NULL, purpose INTEGER NOT NULL, docName TEXT NOT NULL, sort INTEGER NOT NULL, editTime TEXT NOT NULL, active INTEGER NOT NULL)");
        }

        Insert("dbInfo", ("keyName", "version"), ("keyValue", version));
        Insert("dbInfo", ("keyName", "beCareful"), ("keyValue", beCareful ? "1" : "0"));
    }

    public string Path { get; }

    public string? Password { get; }

    public static string Time(double seconds) =>
        Epoch.AddSeconds(seconds).ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    public static DateTime At(double seconds) => Epoch.AddSeconds(seconds);

    public void Style(string tag, string value) => Insert("appStyles", ("tag", tag), ("value", value));

    public long Series(long seriesId, string name, double at, bool active = true, long sort = 0, int tag = 0) =>
        Insert("series", ("seriesId", seriesId), ("name", name), ("desc", ""), ("tag", tag), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public long Book(long booksId, long seriesId, string name, double at, bool active = true, long sort = 0) =>
        Insert("books", ("booksId", booksId), ("parentseriesRow", 0), ("seriesId", seriesId), ("name", name), ("desc", ""), ("tag", 0), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public long Chapter(long chaptersId, long booksId, string name, double at, bool active = true, long sort = 0) =>
        Insert("chapters", ("chaptersId", chaptersId), ("parentbooksRow", 0), ("booksId", booksId), ("name", name), ("desc", ""), ("tag", 0), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public long Scene(long scenesId, long chaptersId, string name, double at, bool active = true, long sort = 0) =>
        Insert("scenes", ("scenesId", scenesId), ("parentchaptersRow", 0), ("chaptersId", chaptersId), ("name", name), ("desc", ""), ("tag", 0), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public long Concept(long conceptsId, int conceptType, string name, double at, bool active = true, long sort = 0, string description = "") =>
        Insert("concepts", ("conceptsId", conceptsId), ("name", name), ("desc", description), ("tag", 0), ("sort", sort), ("conceptType", conceptType), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public long Scratchpad(long scratchpadsId, string name, double at, bool active = true, long sort = 0) =>
        Insert("scratchpads", ("scratchpadsId", scratchpadsId), ("name", name), ("tag", 0), ("desc", ""), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));

    /// <summary>A docMap row: <paramref name="owner"/> owns document <paramref name="documentsId"/>. Purpose 0 is a scene's story text.</summary>
    public long DocMap(LegacyTable owner, long ownerId, long documentsId, int purpose, string docName, double at, bool active = true, long sort = 0)
    {
        var table = TableName(owner);
        return Insert(
            table + "DocMap",
            ("parent" + table + "Row", 0), (table + "Id", ownerId), ("parentdocumentsRow", 0), ("documentsId", documentsId),
            ("purpose", purpose), ("docName", docName), ("sort", sort), ("editTime", Time(at)), ("active", active ? 1 : 0));
    }

    /// <summary>A document revision; its HTML goes in <c>document_search</c> under the same rowid, as TRWEdit3 stored it.</summary>
    public long Document(long documentsId, string html, double at)
    {
        var id = Insert("documents", ("documentsId", documentsId), ("editTime", Time(at)));
        Insert("document_search", ("rowid", id), ("document", html));
        return id;
    }

    public long VersionTag(long documentRowId, string text, double at, bool active = true) =>
        Insert("docVersionTags", ("documentsId", documentRowId), ("text", text), ("editTime", Time(at)), ("active", active ? 1 : 0));

    public void AutoSave(long documentRowId, long documentsId, string html, double at) =>
        Insert("docAutoSave", ("parentdocumentsRow", documentRowId), ("documentsId", documentsId), ("contents", html), ("editTime", Time(at)));

    public long ConceptBookLink(long conceptsId, long booksId, double at, bool active = true) =>
        Insert("conceptBookLink", ("parentbooksRow", 0), ("booksId", booksId), ("parentconceptsRow", 0), ("conceptsId", conceptsId), ("editTime", Time(at)), ("active", active ? 1 : 0));

    /// <summary>A cross-reference from document <paramref name="documentsId"/> to an object, or to a document when <paramref name="toDocument"/> is set.</summary>
    public long CrossReference(long documentsId, LegacyTable table, long targetId, double at, bool active = true, bool toDocument = false)
    {
        var name = TableName(table);
        return toDocument
            ? Insert("crossReferences", ("documentsId", documentsId), (name + "DocMapId", 0), (name + "DocMapDocumentID", targetId), ("editTime", Time(at)), ("active", active ? 1 : 0))
            : Insert("crossReferences", ("documentsId", documentsId), (name + "RowID", 0), (name + "Id", targetId), ("editTime", Time(at)), ("active", active ? 1 : 0));
    }

    public void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string TableName(LegacyTable table) => table switch
    {
        LegacyTable.Series => "series",
        LegacyTable.Books => "books",
        LegacyTable.Chapters => "chapters",
        LegacyTable.Scenes => "scenes",
        LegacyTable.Concepts => "concepts",
        LegacyTable.Scratchpads => "scratchpads",
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    private long Insert(string table, params (string Column, object Value)[] values)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"INSERT INTO {table} ({string.Join(", ", values.Select(v => v.Column))}) VALUES ({string.Join(", ", values.Select((_, i) => "$p" + i))}); SELECT last_insert_rowid();";
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue("$p" + i, values[i].Value);
        }

        return (long)command.ExecuteScalar()!;
    }

    /// <summary>Closes the file so the importer can read it. Call before importing.</summary>
    public string Close()
    {
        _connection.Close();
        return Path;
    }

    public void Dispose()
    {
        _connection.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Leftovers in the temp folder are harmless.
        }
    }
}
