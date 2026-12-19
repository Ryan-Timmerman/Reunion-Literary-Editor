using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;
using ReunionLiterary.Server;
using ReunionLiterary.Server.Accounts;

namespace ReunionLiterary.Server.Tests;

/// <summary>
/// A server in a test: PostgreSQL with both schemas, the data services with sharing on, and Identity. The acting user is a
/// mutable <see cref="CurrentUser"/>, so a test can be signed out (a visitor with an invite), an administrator, or a member.
/// </summary>
public sealed class AccountHarness : IAsyncDisposable
{
    private readonly TestDatabase _database;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    private AccountHarness(TestDatabase database, ServiceProvider provider, TestClock clock, ActingUser user)
    {
        _database = database;
        _provider = provider;
        _scope = provider.CreateAsyncScope();
        Clock = clock;
        CurrentUser = user;
    }

    public TestClock Clock { get; }

    /// <summary>Who the services act for. Starts signed out.</summary>
    public ActingUser CurrentUser { get; }

    public SetupToken Setup => Get<SetupToken>();
    public AccountService Accounts => Get<AccountService>();
    public InviteService Invites => Get<InviteService>();
    public GroupService Groups => Get<GroupService>();
    public UserManager<ReunionIdentityUser> Users => Get<UserManager<ReunionIdentityUser>>();

    public static async Task<AccountHarness> CreateAsync(IDatabaseProvider provider)
    {
        var database = await provider.CreateDatabaseAsync();
        var clock = new TestClock(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero));
        var user = new ActingUser();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(user);
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<ActingUser>());
        services.AddSingleton<IHtmlCleaner, PassThroughHtmlCleaner>();
        database.AddTo(services);
        services.AddReunionServerAccess();
        services.AddReunionAccounts(database.AdminConnectionString!);

        var built = services.BuildServiceProvider();
        var harness = new AccountHarness(database, built, clock, user);
        await harness.Get<DatabaseInitializer>().InitializeAsync();
        await built.MigrateAccountsAsync();
        return harness;
    }

    public T Get<T>()
        where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>Another scope of the same server (its own database contexts), for two requests at the same moment.</summary>
    public AsyncServiceScope NewScope() => _provider.CreateAsyncScope();

    /// <summary>Acts as a signed-in user with a row in <c>Users</c>.</summary>
    public async Task<Guid> SignInAsAsync(string displayName, bool isAdmin)
    {
        var id = Guid.CreateVersion7(Clock.GetUtcNow());
        await Get<UserService>().EnsureAsync(id, displayName);
        CurrentUser.Become(id, isAdmin);
        return id;
    }

    /// <summary>The setup token, made as the server does at startup.</summary>
    public string NewSetupToken() => Setup.Create();

    /// <summary>Raw rows, past row-level security.</summary>
    public ReunionDbContext OpenAdminDb()
    {
        var options = new DbContextOptionsBuilder<ReunionLiterary.Data.Postgres.PostgresReunionDbContext>().UseNpgsql(_database.AdminConnectionString!).Options;
        return new ReunionLiterary.Data.Postgres.PostgresReunionDbContext(options);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
    }
}

/// <summary>The user the harness's services act for; nobody until <see cref="Become"/>.</summary>
public sealed class ActingUser : ICurrentUser
{
    public Guid UserId { get; private set; }
    public bool IsServerAdmin { get; private set; }
    public Core.Protection.IUserKeyRing KeyRing => Core.Protection.EmptyUserKeyRing.Instance;

    /// <summary>The agent token acting for the user (W-14.6), or null for the person themselves.</summary>
    public Guid? AgentTokenId { get; set; }

    public void Become(Guid id, bool isAdmin)
    {
        UserId = id;
        IsServerAdmin = isAdmin;
    }
}
