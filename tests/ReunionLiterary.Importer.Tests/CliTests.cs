using Microsoft.Data.Sqlite;
using ReunionLiterary.Cli;
using ReunionLiterary.Importer.Legacy;
using ReunionLiterary.Importer.Tests.Infrastructure;

namespace ReunionLiterary.Importer.Tests;

/// <summary><c>reunion import</c>: arguments, output files, and leaving nothing behind on failure.</summary>
public sealed class CliTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reunion-cli-");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    private string In(string name) => Path.Combine(_folder.FullName, name);

    [Fact]
    public void Defaults_put_the_database_and_report_next_to_the_file()
    {
        var options = Assert.IsType<ImportOptions>(CommandLine.Parse(["import", In("TRW3.trwedit")], passwordFromEnvironment: null));

        Assert.Equal(In("TRW3.reunion.db"), options.Output);
        Assert.Equal(In("TRW3.reunion.import-report.md"), options.Report);
        Assert.Equal("Local user", options.UserName);
        Assert.Null(options.Password);
        Assert.Null(options.UniverseName);
    }

    [Fact]
    public void Options_are_read_and_the_password_comes_only_from_the_environment()
    {
        var options = Assert.IsType<ImportOptions>(CommandLine.Parse(
            ["import", In("a.trw3"), "--out", In("x.db"), "--name", "Saga", "--user", "Ryan", "--overwrite", "--password"],
            passwordFromEnvironment: "secret"));

        Assert.Equal((In("x.db"), "Saga", "Ryan", "secret", true), (options.Output, options.UniverseName, options.UserName, options.Password, options.Overwrite));
        Assert.True(CommandLine.WantsPasswordPrompt(["import", "a.trw3", "--password"]));
    }

    [Theory]
    [InlineData]
    [InlineData("export")]
    [InlineData("import")]
    [InlineData("import", "a.trw3", "b.trw3")]
    [InlineData("import", "a.trw3", "--bogus")]
    [InlineData("import", "a.trw3", "--overwrite", "--append")]
    public void Bad_arguments_print_usage_as_an_error(params string[] args) =>
        Assert.True(Assert.IsType<CommandLine.Help>(CommandLine.Parse(args, null)).IsError);

    [Fact]
    public async Task Import_writes_the_database_and_the_report()
    {
        using var file = new LegacyFixture();
        file.Series(0, "Series", 10);
        var options = Options(file.Close());

        var exit = await ImportCommand.RunAsync(options, TextWriter.Null);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(options.Output));
        Assert.Contains("PASSED", await File.ReadAllTextAsync(options.Report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_existing_database_is_kept_unless_asked_to_overwrite_or_append()
    {
        using var file = new LegacyFixture();
        file.Series(0, "Series", 10);
        var options = Options(file.Close());
        await ImportCommand.RunAsync(options, TextWriter.Null);

        await Assert.ThrowsAsync<ImportException>(() => ImportCommand.RunAsync(options, TextWriter.Null));
        Assert.Equal(0, await ImportCommand.RunAsync(options with { Append = true }, TextWriter.Null));
        Assert.Equal(2, await CountUniversesAsync(options.Output));
        Assert.Equal(0, await ImportCommand.RunAsync(options with { Overwrite = true }, TextWriter.Null));
        Assert.Equal(1, await CountUniversesAsync(options.Output));
    }

    [Fact]
    public async Task A_failed_import_leaves_no_new_database_behind()
    {
        using var file = new LegacyFixture(version: "9.9.9");
        var options = Options(file.Close());

        await Assert.ThrowsAsync<ImportException>(() => ImportCommand.RunAsync(options, TextWriter.Null));

        Assert.False(File.Exists(options.Output));
    }

    [Fact]
    public async Task Appending_to_a_database_with_several_users_imports_as_its_oldest_user()
    {
        using var file = new LegacyFixture();
        file.Series(1, "Series", at: 0);
        var source = file.Close();
        var first = Options(source);
        Assert.Equal(0, await ImportCommand.RunAsync(first, TextWriter.Null));
        await ExecuteAsync(first.Output, "INSERT INTO Users (Id, DisplayName, CreatedAt) VALUES ('0193f0a0-0000-7000-8000-00000000beef', 'Later', '9999-01-01T00:00:00.000000Z')");

        Assert.Equal(0, await ImportCommand.RunAsync(first with { Append = true }, TextWriter.Null));

        // The same rule as the local apps: the oldest user owns it, and no third user appears.
        Assert.Equal(2L, await ScalarAsync(first.Output, "SELECT count(*) FROM Users"));
        Assert.Equal(1L, await ScalarAsync(first.Output, "SELECT count(DISTINCT OwnerUserId) FROM Universes"));
        Assert.Equal(0L, await ScalarAsync(first.Output, "SELECT count(*) FROM Universes WHERE OwnerUserId = '0193f0a0-0000-7000-8000-00000000beef'"));
    }

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(string database, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private ImportOptions Options(string source) =>
        new(source, In("out.reunion.db"), In("out.import-report.md"), null, "Test User", null, Overwrite: false, Append: false);

    private static async Task<long> CountUniversesAsync(string database)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM Universes";
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
