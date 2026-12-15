using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data;

/// <summary>Startup work for every host: apply migrations, write or refresh the built-in templates (A.12), then rebuild any search index the text pipeline has outgrown (A.8).</summary>
public sealed class DatabaseInitializer(IDbContextFactory<ReunionDbContext> dbFactory, TemplateService templates, SearchIndexService searchIndex)
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false))
        {
            db.RunAsSchemaOwner = true; // the one place that changes the schema
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        await templates.RefreshBuiltInsAsync(ct).ConfigureAwait(false);

        // A change to the search text pipeline (SearchText.IndexVersion) leaves old index rows wrong; this rewrites them (A.8).
        await searchIndex.RebuildStaleAsync(ct).ConfigureAwait(false);
    }
}
