using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Html;
using ReunionLiterary.Importer;
using ReunionLiterary.Importer.Legacy;

namespace ReunionLiterary.Cli;

/// <summary>What <c>reunion import</c> was asked to do.</summary>
internal sealed record ImportOptions(
    string Source,
    string Output,
    string Report,
    string? UniverseName,
    string UserName,
    string? Password,
    bool Overwrite,
    bool Append);

/// <summary>
/// <c>reunion import</c>: converts a TRWEdit3 file into a universe in a local SQLite database (the
/// local apps' format, R-14) and writes the import report (W-07.7) next to it.
/// </summary>
internal static class ImportCommand
{
    /// <summary>The exit code when the import was written but a W-07.7 check failed.</summary>
    public const int ChecksFailed = 2;

    public static async Task<int> RunAsync(ImportOptions options, TextWriter output, CancellationToken ct = default)
    {
        var existed = File.Exists(options.Output);
        if (existed && !options.Overwrite && !options.Append)
        {
            throw new ImportException($"{options.Output} already exists. Use --overwrite to replace it, or --append to add the universe to it.");
        }

        if (existed && options.Overwrite)
        {
            DeleteDatabase(options.Output);
            existed = false;
        }

        var created = !existed;
        Directory.CreateDirectory(Path.GetDirectoryName(options.Output)!);
        try
        {
            var report = await ImportAsync(options, ct).ConfigureAwait(false);
            var text = report.ToText();
            await File.WriteAllTextAsync(options.Report, text, ct).ConfigureAwait(false);
            await output.WriteLineAsync(text.AsMemory(), ct).ConfigureAwait(false);
            await output.WriteLineAsync($"Database: {options.Output}".AsMemory(), ct).ConfigureAwait(false);
            await output.WriteLineAsync($"Report:   {options.Report}".AsMemory(), ct).ConfigureAwait(false);
            return report.Passed ? 0 : ChecksFailed;
        }
        catch when (created)
        {
            // Nothing of the universe was written (one transaction); don't leave an empty database behind.
            DeleteDatabase(options.Output);
            throw;
        }
    }

    private static async Task<ImportReport> ImportAsync(ImportOptions options, CancellationToken ct)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = options.Output, Pooling = false }.ToString();
        var userId = await LocalUserIdAsync(connectionString, ct).ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUser>(new FixedCurrentUser(userId));
        services.AddSingleton<IHtmlCleaner, DocumentHtmlCleaner>();
        services.AddReunionSqlite(connectionString);
        services.AddReunionImporter();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;

        await sp.GetRequiredService<DatabaseInitializer>().InitializeAsync(ct).ConfigureAwait(false);
        await sp.GetRequiredService<UserService>().EnsureAsync(userId, options.UserName, ct).ConfigureAwait(false);
        return await sp.GetRequiredService<Trw3Importer>().ImportAsync(options.Source, options.Password, options.UniverseName, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The user who owns the import. A database that already has exactly one user (a local app's) keeps
    /// it; otherwise a new user is created.
    /// </summary>
    private static async Task<Guid> LocalUserIdAsync(string connectionString, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<SqliteReunionDbContext>().UseSqlite(connectionString).Options;
        await using var db = new SqliteReunionDbContext(options);
        if (await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && (await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false)).Any())
        {
            var users = await db.Users.Select(u => u.Id).Take(2).ToListAsync(ct).ConfigureAwait(false);
            if (users.Count == 1)
            {
                return users[0];
            }
        }

        return Ids.New(TimeProvider.System);
    }

    private static void DeleteDatabase(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { path, path + "-wal", path + "-shm", path + "-journal" }.Where(File.Exists))
        {
            File.Delete(file);
        }
    }
}
