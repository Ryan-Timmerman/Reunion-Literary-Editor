using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data;

/// <summary>Startup work for every host: apply migrations, then write or refresh the built-in templates (A.12).</summary>
public sealed class DatabaseInitializer(IDbContextFactory<ReunionDbContext> dbFactory, TemplateService templates)
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false))
        {
            db.RunAsSchemaOwner = true; // the one place that changes the schema
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        await templates.RefreshBuiltInsAsync(ct).ConfigureAwait(false);
    }
}
