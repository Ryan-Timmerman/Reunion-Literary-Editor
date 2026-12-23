using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data;

/// <summary>Registers the data services. A provider project adds the database (<c>AddReunionSqlite</c> / <c>AddReunionPostgres</c>).</summary>
public static class DataServiceCollectionExtensions
{
    /// <summary>
    /// Adds the data services. The host must register an <see cref="ICurrentUser"/> (scoped: one per
    /// Blazor circuit or operation) and an <see cref="IHtmlCleaner"/>. There is deliberately no default
    /// cleaner: a host that forgets it fails as soon as it resolves a data service, instead of storing
    /// unsanitized HTML (F-41.3). <see cref="PassThroughHtmlCleaner"/> is for tests only.
    /// The placeholders for later phases (<see cref="AllowAllUniverseAccess"/>,
    /// <see cref="AllowAllUniverseCapabilities"/>, <see cref="PassThroughContentProtector"/>) are added
    /// only if nothing else was registered first.
    /// </summary>
    public static IServiceCollection AddReunionData(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IUniverseAccess, AllowAllUniverseAccess>();
        services.TryAddScoped<IUniverseCapabilities, AllowAllUniverseCapabilities>();
        services.TryAddScoped<IContentProtector, PassThroughContentProtector>();
        services.TryAddSingleton<IAccessIndex, NoAccessIndex>();
        services.TryAddSingleton<AccessEvents>();

        services.TryAddScoped<DataServiceDependencies>();
        services.TryAddScoped<UserService>();
        services.TryAddScoped<TemplateService>();
        services.TryAddScoped<UniverseService>();
        services.TryAddScoped<StructureService>();
        services.TryAddScoped<NodeService>();
        services.TryAddScoped<DocumentService>();
        services.TryAddScoped<ReferenceService>();
        services.TryAddScoped<SettingsService>();
        services.TryAddScoped<SnapshotService>();
        services.TryAddScoped<StatisticsService>();
        services.TryAddScoped<ExportService>();
        services.TryAddScoped<DailyCountsService>();
        services.TryAddScoped<SearchService>();
        services.TryAddScoped<SearchIndexService>();
        services.TryAddScoped<PreferenceService>();
        services.TryAddScoped<ImportService>();
        services.TryAddScoped<SharingService>();
        services.TryAddScoped<GroupService>();
        services.TryAddScoped<InviteService>();
        services.TryAddScoped<AdminService>();
        services.TryAddScoped<ServerSettingsService>();
        services.TryAddScoped<AgentService>();
        services.TryAddScoped<AgentUnwindService>();
        services.TryAddScoped<StructureDesignService>();
        services.TryAddScoped<DatabaseInitializer>();
        return services;
    }

    /// <summary>
    /// Turns on the server's sharing (Phase 6): access is checked against <c>UniverseAccess</c> and every change to an
    /// owner, grant or membership keeps it up to date. Needs the PostgreSQL model (A.2); call it after
    /// <c>AddReunionPostgres</c>. Local apps and the development web host don't call it.
    /// </summary>
    public static IServiceCollection AddReunionServerAccess(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<IUniverseAccess, ServerUniverseAccess>());
        services.Replace(ServiceDescriptor.Singleton<IAccessIndex, ServerAccessIndex>());
        services.TryAddSingleton<GuestAccessService>();
        return services;
    }

    /// <summary>Exposes a provider's context factory as <c>IDbContextFactory&lt;ReunionDbContext&gt;</c>.</summary>
    public static IServiceCollection AddReunionContextFactory<TContext>(this IServiceCollection services)
        where TContext : ReunionDbContext
    {
        services.TryAddSingleton<IDbContextFactory<ReunionDbContext>>(
            sp => new ReunionDbContextFactory<TContext>(sp.GetRequiredService<IDbContextFactory<TContext>>()));
        return services;
    }
}
