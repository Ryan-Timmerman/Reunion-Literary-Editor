using Microsoft.EntityFrameworkCore;

namespace ReunionLiterary.Data;

/// <summary>
/// Hands out the provider's context as the provider-neutral <see cref="ReunionDbContext"/>, so
/// services depend on <c>IDbContextFactory&lt;ReunionDbContext&gt;</c> whatever the provider.
/// Services create one short-lived context per operation (A.11).
/// </summary>
public sealed class ReunionDbContextFactory<TContext>(IDbContextFactory<TContext> inner) : IDbContextFactory<ReunionDbContext>
    where TContext : ReunionDbContext
{
    public ReunionDbContext CreateDbContext() => inner.CreateDbContext();

    public async Task<ReunionDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        await inner.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
}
