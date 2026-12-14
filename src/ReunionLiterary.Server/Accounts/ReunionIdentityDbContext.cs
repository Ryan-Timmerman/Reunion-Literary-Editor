using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// The ASP.NET Core Identity tables (A.2 "Also server only"): accounts, passwords, passkeys and external logins, with GUID keys
/// equal to <c>Users.Id</c>. A context of its own, with its own migrations and history table, so the Reunion model and the data
/// project stay free of ASP.NET.
/// </summary>
public class ReunionIdentityDbContext(DbContextOptions<ReunionIdentityDbContext> options)
    : IdentityDbContext<ReunionIdentityUser, IdentityRole<Guid>, Guid>(options)
{
    /// <summary>The migrations history table, apart from the Reunion context's (two contexts, one database).</summary>
    public const string HistoryTable = "__IdentityMigrationsHistory";

    /// <summary>Identity's options as they must be for the schema: version 3 has the passkey table.</summary>
    internal static void ConfigureStores(IdentityOptions options) => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
}

/// <summary>Used only by the EF tools; it sets the schema version the way the app does, so the migration includes passkeys.</summary>
internal sealed class IdentityDesignTimeFactory : IDesignTimeDbContextFactory<ReunionIdentityDbContext>
{
    public ReunionIdentityDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<IdentityOptions>>(Options.Create(Configure(new IdentityOptions())));
        var options = new DbContextOptionsBuilder<ReunionIdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=reunion_design_time", n => n.MigrationsHistoryTable(ReunionIdentityDbContext.HistoryTable))
            .UseApplicationServiceProvider(services.BuildServiceProvider());
        return new ReunionIdentityDbContext(options.Options);
    }

    private static IdentityOptions Configure(IdentityOptions options)
    {
        ReunionIdentityDbContext.ConfigureStores(options);
        return options;
    }
}
