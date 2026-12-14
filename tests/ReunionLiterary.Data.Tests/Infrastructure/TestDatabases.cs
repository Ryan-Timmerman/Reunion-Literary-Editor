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

    /// <summary>A connection string that bypasses row-level security (a superuser), for looking at rows as they are. Null on SQLite.</summary>
    public virtual string? AdminConnectionString => null;

    /// <summary>The connection string the app under test uses (PostgreSQL: the owner login, or the superuser for the plain tests). Null on SQLite.</summary>
    public virtual string? AppConnectionString => null;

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

    private const string AppRoleName = "reunion_app";
    private const string AppRolePassword = "reunion_test_password";

    // The role that owns the test databases when they run as the production server does (A.11): an ordinary login role, not a
    // superuser, that connects, owns the tables and drops to reunion_app on every connection. CREATEROLE because the first
    // migration makes reunion_app.
    private const string OwnerRoleName = "reunion_test_owner";
    private const string OwnerRolePassword = "reunion_test_owner_password";

    public async ValueTask InitializeAsync()
    {
        AsAppRole = new AppRoleProvider(this);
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

            await ExecuteAsync(
                $"DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{OwnerRoleName}') THEN "
                + $"CREATE ROLE {OwnerRoleName} LOGIN PASSWORD '{OwnerRolePassword}' CREATEROLE; END IF; END $$");
            await ExecuteAsync($"DROP DATABASE IF EXISTS \"{TemplateDatabase}\" WITH (FORCE)");
            await ExecuteAsync($"CREATE DATABASE \"{TemplateDatabase}\" OWNER {OwnerRoleName}");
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

    /// <summary>
    /// The same server, but the app connects as <c>reunion_app</c>, who isn't a superuser, so row-level security applies
    /// (A.11). The template's migration made the role; here it gets a password so it can log in.
    /// </summary>
    public IDatabaseProvider AsAppRole { get; private set; } = null!;

    public async Task<TestDatabase> CreateDatabaseAsync() => await CreateDatabaseAsync(useAppRole: false);

    internal async Task<TestDatabase> CreateDatabaseAsync(bool useAppRole)
    {
        if (_unavailable is not null)
        {
            Assert.Skip($"PostgreSQL isn't available ({_unavailable}). Set REUNION_TEST_POSTGRES or start Docker.");
        }

        var name = $"reunion_test_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{TemplateDatabase}\" OWNER {OwnerRoleName}");
        var admin = ConnectionStringFor(name);
        return new PostgresTestDatabase(this, useAppRole ? OwnerConnectionStringFor(name) : admin, admin, name, enforceRowSecurity: useAppRole);
    }

    /// <summary>The ordinary owner login: what the real server connects as (A.11).</summary>
    private string OwnerConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(ConnectionStringFor(database)) { Username = OwnerRoleName, Password = OwnerRolePassword }.ToString();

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
        services.AddReunionPostgres(OwnerConnectionStringFor(TemplateDatabase)); // migrated by the owner role, as on a real server
        await using (var provider = services.BuildServiceProvider())
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        }

        // CREATE DATABASE … TEMPLATE needs the template to have no open connections.
        NpgsqlConnection.ClearAllPools();
    }

    private sealed class AppRoleProvider(PostgresServer server) : IDatabaseProvider
    {
        public Task<TestDatabase> CreateDatabaseAsync() => server.CreateDatabaseAsync(useAppRole: true);
    }

    private sealed class PostgresTestDatabase(PostgresServer server, string connectionString, string adminConnectionString, string name, bool enforceRowSecurity) : TestDatabase
    {
        public override string? AdminConnectionString => adminConnectionString;

        public override string? AppConnectionString => connectionString;

        public override void AddTo(IServiceCollection services) => services.AddReunionPostgres(connectionString, enforceRowSecurity);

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
