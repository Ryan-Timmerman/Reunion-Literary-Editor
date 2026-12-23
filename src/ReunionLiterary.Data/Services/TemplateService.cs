using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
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

    /// <summary>Every template, archived ones included, for the administrator's list (F-111.3): built-ins first, then by name.</summary>
    public async Task<IReadOnlyList<TemplateDetail>> ListAllAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.UniverseTemplates.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderByDescending(t => t.IsBuiltIn).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(ToDetail)];
    }

    /// <summary>One template with its structure and the version an edit must name.</summary>
    public async Task<TemplateDetail> GetAsync(Guid templateId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return ToDetail(await FindAsync(db, templateId, ct).ConfigureAwait(false));
    }

    /// <summary>Adds a template made from a structure (F-111.3). The structure is validated first (F-111.5).</summary>
    public async Task<TemplateDetail> CreateAsync(string name, string description, UniverseStructure structure, CancellationToken ct = default)
        => await AddAsync(name, description, structure, sourceUniverseId: null, ct).ConfigureAwait(false);

    /// <summary>
    /// Saves a universe's structure, with its tag palette and settings as the defaults, as a new template (F-111.3). Never content.
    /// The administrator needs no access to the universe (F-111.1).
    /// </summary>
    public async Task<TemplateDetail> CreateFromUniverseAsync(Guid universeId, string name, string description, CancellationToken ct = default)
    {
        RequireAdmin();
        UniverseStructure structure;
        await using (var db = await OpenAsync(ct).ConfigureAwait(false))
        {
            if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
            {
                throw NotFound("universe", universeId);
            }

            structure = await StructureService.ReadStructureAsync(db, universeId, ct).ConfigureAwait(false);

            // The author's name is a person's, not a default for whoever uses the template.
            structure = structure with
            {
                Settings = structure.Settings.Where(p => p.Key != UniverseSettingKeys.ManuscriptAuthorName).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            };
        }

        return await AddAsync(name, description, structure, universeId, ct).ConfigureAwait(false);
    }

    /// <summary>A copy of any template, built-ins included, which can then be edited (F-111.4).</summary>
    public async Task<TemplateDetail> DuplicateAsync(Guid templateId, string name, CancellationToken ct = default)
    {
        var source = await GetAsync(templateId, ct).ConfigureAwait(false);
        return await AddAsync(name, source.Description, source.Structure, source.SourceUniverseId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces a template's name, description and structure. Built-in templates are read-only (F-111.4). Fails with
    /// <see cref="DataErrorCode.Conflict"/> if the template changed since <paramref name="expectedUpdatedAt"/> (A.12).
    /// Universes already made from it keep their copy (F-110.5).
    /// </summary>
    public async Task<TemplateDetail> UpdateAsync(
        Guid templateId, string name, string description, UniverseStructure structure, DateTime expectedUpdatedAt, CancellationToken ct = default)
    {
        RequireAdmin();
        CheckText(name, description);
        UniverseService.EnsureValid(structure);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var row = await FindAsync(db, templateId, ct).ConfigureAwait(false);
        RequireEditable(row);
        if (row.UpdatedAt != expectedUpdatedAt)
        {
            throw new DataException(DataErrorCode.Conflict, "Someone else changed this template. Reload it and make your changes again.");
        }

        // A conditional update, not a read-then-write: two saves that both read the same UpdatedAt would each pass the check above, and
        // the second would silently replace the first. Only one of them matches the row as it is now.
        var now = WriteTime(row.UpdatedAt);
        var trimmed = name.Trim();
        var definition = StructureJson.Serialize(structure);
        var version = structure.DefinitionVersion;
        var changed = await db.UniverseTemplates.Where(t => t.Id == templateId && t.UpdatedAt == expectedUpdatedAt)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Name, trimmed)
                .SetProperty(t => t.Description, description)
                .SetProperty(t => t.Definition, definition)
                .SetProperty(t => t.DefinitionVersion, version)
                .SetProperty(t => t.UpdatedAt, now), ct).ConfigureAwait(false);
        if (changed != 1)
        {
            throw new DataException(DataErrorCode.Conflict, "Someone else changed this template. Reload it and make your changes again.");
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new TemplateDetail(row.Id, row.Key, trimmed, description, row.IsBuiltIn, row.IsArchived, now, row.SourceUniverseId, structure);
    }

    /// <summary>Hides a template from the create-universe list, or shows it again. Built-ins can't be archived (F-111.4).</summary>
    public async Task SetArchivedAsync(Guid templateId, bool archived, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var row = await FindAsync(db, templateId, ct).ConfigureAwait(false);
        RequireEditable(row);
        if (row.IsArchived != archived)
        {
            row.IsArchived = archived;
            row.UpdatedAt = WriteTime(row.UpdatedAt);
            await SaveAsync(db, ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private async Task<TemplateDetail> AddAsync(string name, string description, UniverseStructure structure, Guid? sourceUniverseId, CancellationToken ct)
    {
        RequireAdmin();
        CheckText(name, description);
        UniverseService.EnsureValid(structure);
        var now = WriteTime();
        var row = new UniverseTemplate
        {
            Id = NewId(),
            Name = name.Trim(),
            Description = description,
            Definition = StructureJson.Serialize(structure),
            DefinitionVersion = structure.DefinitionVersion,
            SourceUniverseId = sourceUniverseId,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = UserId,
        };
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        db.UniverseTemplates.Add(row);
        await SaveAsync(db, ct).ConfigureAwait(false);
        return ToDetail(row);
    }

    private void RequireAdmin()
    {
        if (!IsPersonAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can manage templates.");
        }
    }

    private static void RequireEditable(UniverseTemplate row)
    {
        if (row.IsBuiltIn)
        {
            throw new DataException(DataErrorCode.Invalid, $"The built-in template '{row.Name}' is read-only. Duplicate it to change it.");
        }
    }

    private static void CheckText(string name, string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new DataException(DataErrorCode.Invalid, "A template needs a name of 1 to 200 characters.");
        }

        DataException.EnsureStorable(name);
        DataException.EnsureStorable(description);
    }

    private static async Task<UniverseTemplate> FindAsync(ReunionDbContext db, Guid templateId, CancellationToken ct) =>
        await db.UniverseTemplates.SingleOrDefaultAsync(t => t.Id == templateId, ct).ConfigureAwait(false)
        ?? throw NotFound("template", templateId);

    private static TemplateDetail ToDetail(UniverseTemplate row) =>
        new(row.Id, row.Key, row.Name, row.Description, row.IsBuiltIn, row.IsArchived, row.UpdatedAt, row.SourceUniverseId, ReadDefinition(row));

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
