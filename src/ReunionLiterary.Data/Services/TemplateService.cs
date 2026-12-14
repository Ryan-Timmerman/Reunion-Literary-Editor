using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Universe templates (F-110, A.12): the built-ins written on startup, and the list offered when creating a universe.</summary>
public sealed class TemplateService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// Writes or refreshes the built-in templates (A.9) from the definitions embedded in Core.
    /// Runs on startup; changes nothing when they are already up to date.
    /// </summary>
    /// <returns>How many rows were inserted or updated.</returns>
    public async Task<int> RefreshBuiltInsAsync(CancellationToken ct = default)
    {
        // Startup refresh: no one is signed in, and the templates belong to the server (A.11).
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        var ids = BuiltInTemplates.All.Select(t => t.Id).ToList();
        var stored = await db.UniverseTemplates.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct).ConfigureAwait(false);
        var now = UtcTime.Now(Deps.Clock);
        var changed = 0;
        foreach (var builtIn in BuiltInTemplates.All)
        {
            var definition = StructureJson.Serialize(builtIn.Structure);
            if (!stored.TryGetValue(builtIn.Id, out var row))
            {
                db.UniverseTemplates.Add(new UniverseTemplate
                {
                    Id = builtIn.Id,
                    Key = builtIn.Key,
                    Name = builtIn.Name,
                    Description = builtIn.Description,
                    IsBuiltIn = true,
                    Definition = definition,
                    DefinitionVersion = builtIn.Structure.DefinitionVersion,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
                changed++;
            }
            else if (row.Name != builtIn.Name || row.Description != builtIn.Description || row.Definition != definition
                || row.DefinitionVersion != builtIn.Structure.DefinitionVersion || row.Key != builtIn.Key || !row.IsBuiltIn)
            {
                row.Key = builtIn.Key;
                row.Name = builtIn.Name;
                row.Description = builtIn.Description;
                row.IsBuiltIn = true;
                row.Definition = definition;
                row.DefinitionVersion = builtIn.Structure.DefinitionVersion;
                row.UpdatedAt = now;
                changed++;
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return changed;
    }

    /// <summary>Templates offered when creating a universe (not archived): built-ins first, then by name.</summary>
    public async Task<IReadOnlyList<TemplateSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.UniverseTemplates.AsNoTracking().Where(t => !t.IsArchived)
            .Select(t => new TemplateSummary(t.Id, t.Key, t.Name, t.Description, t.IsBuiltIn))
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderByDescending(t => t.IsBuiltIn).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>A template's structure.</summary>
    public async Task<UniverseStructure> GetStructureAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var row = await db.UniverseTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == templateId, ct).ConfigureAwait(false)
            ?? throw NotFound("template", templateId);
        return ReadDefinition(row);
    }

    /// <summary>
    /// Deserializes a stored definition. Older format versions would be upgraded here (A.12);
    /// version 1 is the only one so far.
    /// </summary>
    internal static UniverseStructure ReadDefinition(UniverseTemplate row)
    {
        if (row.DefinitionVersion > UniverseStructure.CurrentDefinitionVersion)
        {
            throw new DataException(DataErrorCode.InvalidStructure,
                $"The template '{row.Name}' was made by a newer version of the app (format {row.DefinitionVersion}).");
        }

        return StructureJson.Deserialize(row.Definition);
    }
}
