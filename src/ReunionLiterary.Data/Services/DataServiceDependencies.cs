using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Access;

namespace ReunionLiterary.Data.Services;

/// <summary>What every data service needs, in one object so constructors stay short.</summary>
public sealed class DataServiceDependencies(
    IDbContextFactory<ReunionDbContext> dbFactory,
    TimeProvider clock,
    ICurrentUser user,
    IUniverseAccess access,
    IContentProtector protector,
    IHtmlCleaner htmlCleaner,
    IAccessIndex accessIndex,
    AccessEvents accessEvents,
    IUniverseCapabilities capabilities)
{
    public IDbContextFactory<ReunionDbContext> DbFactory { get; } = dbFactory;
    public TimeProvider Clock { get; } = clock;
    public ICurrentUser User { get; } = user;
    public IUniverseAccess Access { get; } = access;
    public IContentProtector Protector { get; } = protector;
    public IHtmlCleaner HtmlCleaner { get; } = htmlCleaner;
    public IAccessIndex AccessIndex { get; } = accessIndex;
    public AccessEvents AccessEvents { get; } = accessEvents;
    public IUniverseCapabilities Capabilities { get; } = capabilities;
}
