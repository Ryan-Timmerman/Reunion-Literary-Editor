using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Server.Accounts;

namespace ReunionLiterary.Server;

/// <summary>Registers the server's accounts (Phase 6).</summary>
public static class ServerServiceCollectionExtensions
{
    /// <summary>
    /// Adds ASP.NET Core Identity on the PostgreSQL database in <paramref name="connectionString"/>, the cookie sign-in, the first-run
    /// setup token and <see cref="AccountService"/>. Passwords work over plain HTTP; passkeys need HTTPS or localhost (W-01.5).
    /// </summary>
    public static IServiceCollection AddReunionAccounts(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<ReunionIdentityDbContext>(o => o.UseNpgsql(connectionString, n => n.MigrationsHistoryTable(ReunionIdentityDbContext.HistoryTable)));
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = IdentityConstants.ApplicationScheme;
                o.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();
        services.AddIdentityCore<ReunionIdentityUser>(o =>
            {
                ReunionIdentityDbContext.ConfigureStores(o);
                o.User.RequireUniqueEmail = false;
                o.SignIn.RequireConfirmedAccount = false;
                o.Password.RequiredLength = 10;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 8;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddEntityFrameworkStores<ReunionIdentityDbContext>()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<ReunionClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();
        // The cookie is checked against the account's security stamp every minute, not every 30: a demoted or disabled account's
        // cookie stops working quickly, and a circuit also checks once when it starts (ReunionAuthenticationStateProvider).
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
        services.ConfigureApplicationCookie(o =>
        {
            o.LoginPath = "/login";
            o.Cookie.Name = "reunion.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromDays(14);
            o.SlidingExpiration = true;
        });

        services.TryAddSingleton<SetupToken>();
        services.TryAddScoped<AccountService>();
        services.TryAddScoped<IAccountManager>(sp => sp.GetRequiredService<AccountService>());
        services.TryAddScoped<WebCurrentUser>();

        // Circuits re-check the account every minute (W-03.8). Replaces the default, which never does.
        services.Replace(ServiceDescriptor.Scoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, ReunionAuthenticationStateProvider>());
        return services;
    }

    /// <summary>Applies the Identity migrations. Call at startup, after the Reunion database is migrated.</summary>
    public static async Task MigrateAccountsAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReunionIdentityDbContext>();
        await db.Database.MigrateAsync(ct).ConfigureAwait(false);

        // The Reunion database's default privileges hand every new table to the row-level-security role (A.11). The sign-in tables
        // (password hashes, the administrator flag) and the migration history aren't the app's data: it must never read or write them
        // through its restricted role. Run again on every start, so a table a later migration adds is covered too.
        await db.Database.ExecuteSqlRawAsync(
            """
            DO $revoke$
            DECLARE t text;
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'reunion_app') THEN
                    FOR t IN SELECT tablename FROM pg_tables
                             WHERE schemaname = 'public' AND (tablename LIKE 'AspNet%' OR tablename LIKE '\_\_%MigrationsHistory')
                    LOOP
                        EXECUTE format('REVOKE ALL ON TABLE %I FROM reunion_app', t);
                    END LOOP;
                END IF;
            END $revoke$;
            """, ct).ConfigureAwait(false);
    }
}
