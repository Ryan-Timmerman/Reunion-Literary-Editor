using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Postgres;
using ReunionLiterary.Data.Sqlite;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ReunionLiterary.Data.Tests.Infrastructure.PostgresServer))]

namespace ReunionLiterary.Data.Tests.Infrastructure;

/// <summary>Makes an empty, migrated database for one test.</summary>
public interface IDatabaseProvider
{
    Task<TestDatabase> CreateDatabaseAsync();
}

/// <summary>One test's database; registers the provider's services and is removed afterwards.</summary>
public abstract class TestDatabase : IAsyncDisposable
{
    public abstract void AddTo(IServiceCollection services);

    public abstract ValueTask DisposeAsync();
}

/// <summary>A SQLite file per test, in the temp folder.</summary>
public sealed class SqliteProvider : IDatabaseProvider
{
    public static SqliteProvider Instance { get; } = new();

    public Task<TestDatabase> CreateDatabaseAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "reunion-tests");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Guid.NewGuid():N}.db");
        // No pooling, so the file is closed (and can be deleted) when each context is disposed.
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        return Task.FromResult<TestDatabase>(new SqliteTestDatabase(path, connectionString));
    }

    private sealed class SqliteTestDatabase(string path, string connectionString) : TestDatabase
    {
        public override void AddTo(IServiceCollection services) => services.AddReunionSqlite(connectionString);

        public override ValueTask DisposeAsync()
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            {
                File.Delete(file);
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// One PostgreSQL server for the whole test run: the one in <c>REUNION_TEST_POSTGRES</c> (a connection
/// string with rights to create databases), or else a Testcontainers container (needs Docker).
/// <c>REUNION_TEST_POSTGRES=none</c> skips the PostgreSQL tests without trying.
/// A migrated template database is made once; each test gets a copy of it.
/// If neither is available the PostgreSQL tests are skipped, unless <c>REUNION_REQUIRE_POSTGRES=true</c>
/// (set in CI), which makes them fail instead.
/// </summary>
public sealed class PostgresServer : IDatabaseProvider, IAsyncLifetime
{
    private const string TemplateDatabase = "reunion_test_template";
    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _unavailable;

    private static bool Required =>
        string.Equals(Environment.GetEnvironmentVariable("REUNION_REQUIRE_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase);

    public async ValueTask InitializeAsync()
    {
        try
        {
            var configured = Environment.GetEnvironmentVariable("REUNION_TEST_POSTGRES");
            if (string.Equals(configured, "none", StringComparison.OrdinalIgnoreCase))
            {
                _unavailable = "turned off by REUNION_TEST_POSTGRES=none";
                return;
            }

            if (!string.IsNullOrWhiteSpace(configured))
            {
                _adminConnectionString = configured;
            }
            else
            {
                // The Debian image, not Alpine: its default collation (en_US.utf8) is language-aware like
                // most real installs, so the sort-order test only passes because of COLLATE "C" (A.6).
                _container = new PostgreSqlBuilder("postgres:17").Build();
                await _container.StartAsync();
                _adminConnectionString = _container.GetConnectionString();
            }

            await ExecuteAsync($"DROP DATABASE IF EXISTS \"{TemplateDatabase}\" WITH (FORCE)");
            await ExecuteAsync($"CREATE DATABASE \"{TemplateDatabase}\"");
            await MigrateTemplateAsync();
        }
        catch (Exception ex) when (!Required)
        {
            _unavailable = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        if (_unavailable is not null)
        {
            Assert.Skip($"PostgreSQL isn't available ({_unavailable}). Set REUNION_TEST_POSTGRES or start Docker.");
        }

        var name = $"reunion_test_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{TemplateDatabase}\"");
        return new PostgresTestDatabase(this, ConnectionStringFor(name), name);
    }

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = database }.ToString();

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task MigrateTemplateAsync()
    {
        var services = new ServiceCollection();
        services.AddScoped<ICurrentUser>(_ => new FixedCurrentUser(Guid.Empty));
        services.AddSingleton<ReunionLiterary.Core.Text.IHtmlCleaner, ReunionLiterary.Core.Text.PassThroughHtmlCleaner>();
        services.AddReunionPostgres(ConnectionStringFor(TemplateDatabase));
        await using (var provider = services.BuildServiceProvider())
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        }

        // CREATE DATABASE … TEMPLATE needs the template to have no open connections.
        NpgsqlConnection.ClearAllPools();
    }

    private sealed class PostgresTestDatabase(PostgresServer server, string connectionString, string name) : TestDatabase
    {
        public override void AddTo(IServiceCollection services) => services.AddReunionPostgres(connectionString);

        public override async ValueTask DisposeAsync()
        {
            using (var connection = new NpgsqlConnection(connectionString))
            {
                NpgsqlConnection.ClearPool(connection);
            }

            await server.ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
        }
    }
}
