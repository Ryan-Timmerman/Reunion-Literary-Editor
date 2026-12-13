using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data.Tests.Infrastructure;

/// <summary>
/// Everything one test needs: a fresh database, the services wired as a host would wire them,
/// a fake clock, and a signed-in user.
/// </summary>
public sealed class DataHarness : IAsyncDisposable
{
    /// <summary>The fake clock starts here; tests move it with <see cref="Tick"/>.</summary>
    public static readonly DateTimeOffset Start = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly TestDatabase _database;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    private DataHarness(TestDatabase database, ServiceProvider provider, TestClock clock, TestUser user)
    {
        _database = database;
        _provider = provider;
        _scope = provider.CreateAsyncScope();
        Clock = clock;
        User = user;
    }

    public TestClock Clock { get; }

    /// <summary>The signed-in user; tests may make it a server admin.</summary>
    public TestUser User { get; }

    public Guid UserId => User.UserId;

    public UniverseService Universes => Get<UniverseService>();
    public NodeService Nodes => Get<NodeService>();
    public DocumentService Documents => Get<DocumentService>();
    public ReferenceService References => Get<ReferenceService>();
    public SettingsService Settings => Get<SettingsService>();
    public SnapshotService Snapshots => Get<SnapshotService>();
    public TemplateService Templates => Get<TemplateService>();
    public UserService Users => Get<UserService>();
    public ImportService Imports => Get<ImportService>();

    /// <summary>A fresh database on <paramref name="provider"/>; <paramref name="configure"/> registers replacements (e.g. a content protector) before the defaults.</summary>
    public static async Task<DataHarness> CreateAsync(IDatabaseProvider provider, Action<IServiceCollection>? configure = null)
    {
        var database = await provider.CreateDatabaseAsync();
        var clock = new TestClock(Start);
        var user = new TestUser(Guid.CreateVersion7(Start));

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(user);
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<TestUser>());
        services.AddSingleton<IHtmlCleaner, PassThroughHtmlCleaner>();
        configure?.Invoke(services);
        database.AddTo(services);

        var harness = new DataHarness(database, services.BuildServiceProvider(), clock, user);
        await harness.Get<DatabaseInitializer>().InitializeAsync();
        await harness.Users.EnsureAsync(user.UserId, "Test User");
        return harness;
    }

    public T Get<T>()
        where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>Moves the clock forward (one second by default), so the next write has a later timestamp.</summary>
    public DateTime Tick(TimeSpan? by = null)
    {
        Clock.Advance(by ?? TimeSpan.FromSeconds(1));
        return Clock.GetUtcNow().UtcDateTime;
    }

    /// <summary>The clock's current time, as a UTC <see cref="DateTime"/>.</summary>
    public DateTime Now => Clock.GetUtcNow().UtcDateTime;

    /// <summary>A context for looking at raw rows.</summary>
    public Task<ReunionDbContext> OpenDbAsync() => Get<IDbContextFactory<ReunionDbContext>>().CreateDbContextAsync();

    /// <summary>A universe from the TRWEdit3 Classic template, with its type IDs by system key.</summary>
    public async Task<ClassicUniverse> CreateClassicAsync(string name = "Test Universe")
    {
        var summary = await Universes.CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, name, "A universe for tests");
        var structure = await Universes.GetStructureRowsAsync(summary.Id);
        var types = structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        var references = structure.ReferenceTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        return new ClassicUniverse(summary, types, references);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
    }
}

/// <summary>The test's signed-in user. Unlike <see cref="FixedCurrentUser"/>, a test can make it a server admin.</summary>
public sealed class TestUser(Guid userId) : ICurrentUser
{
    public Guid UserId { get; } = userId;
    public bool IsServerAdmin { get; set; }
    public IUserKeyRing KeyRing => EmptyUserKeyRing.Instance;
}

/// <summary>A TRWEdit3 Classic universe: node type and reference type IDs by system key (A.9).</summary>
public sealed record ClassicUniverse(UniverseSummary Summary, IReadOnlyDictionary<string, Guid> Types, IReadOnlyDictionary<string, Guid> ReferenceTypes)
{
    public Guid Id => Summary.Id;
    public Guid Root => Summary.RootNodeId;
}

/// <summary>Base for test classes: a harness per test, on the provider the subclass chooses.</summary>
public abstract class DataTestBase(IDatabaseProvider provider) : IAsyncLifetime
{
    private DataHarness? _harness;

    protected DataHarness H => _harness ?? throw new InvalidOperationException("Not initialized.");

    protected IDatabaseProvider Provider { get; } = provider;

    public async ValueTask InitializeAsync() => _harness = await DataHarness.CreateAsync(Provider, ConfigureServices);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Override to register replacement services for every test in the class.</summary>
    protected virtual void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
    }

    /// <summary>Asserts that <paramref name="action"/> fails with <paramref name="code"/>.</summary>
    protected static async Task<DataException> AssertFailsAsync(DataErrorCode code, Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<DataException>(action);
        Assert.Equal(code, ex.Code);
        return ex;
    }
}
