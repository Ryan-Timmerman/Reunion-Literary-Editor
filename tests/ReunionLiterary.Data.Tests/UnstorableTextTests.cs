using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Text the database can't hold (a NUL, or half of a surrogate pair: usually pasted, and invisible) is refused with a message on every
/// write path, not left to fail in the database driver, which would end the user's page (A.4).
/// </summary>
public abstract class UnstorableTextTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : UnstorableTextTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : UnstorableTextTests(server);

    // Theory data can't carry half a pair (it isn't valid Unicode to serialize), so each test loops.
    private static readonly string[] s_bad = ["Sa\0ga", "Sa\ud83dga", "Saga\ude00"];

    private static async Task RefusedAsync(Func<Task> write)
    {
        var refused = await Assert.ThrowsAsync<DataException>(write);
        Assert.Equal(DataErrorCode.Invalid, refused.Code);
        Assert.Contains("can't be saved", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Sa", refused.Message, StringComparison.Ordinal); // never content (A.13 rule 8)
    }

    [Fact]
    public async Task A_universe_with_text_that_cannot_be_stored_is_refused_and_nothing_is_created_A4()
    {
        foreach (var bad in s_bad)
        {
            await RefusedAsync(() => H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, bad));
            await RefusedAsync(() => H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Fine", bad));
        }

        Assert.Empty(await H.Universes.ListAsync());
        await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Emoji 😀", "Two\r\nlines\tand a tab"); // whole pairs and line breaks are fine
    }

    [Fact]
    public async Task Creating_and_editing_items_and_labelling_versions_refuse_it_A4()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Series");
        var document = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Notes");
        var revision = (await H.Documents.GetAsync(document.NodeId))!.RevisionId;
        foreach (var bad in s_bad)
        {
            await RefusedAsync(() => H.Nodes.CreateAsync(u.Root, u.Types["series"], bad));
            await RefusedAsync(() => H.Nodes.EditAsync(series.RevisionId, new NodeEdit(bad, "", Tag.Default)));
            await RefusedAsync(() => H.Nodes.EditAsync(series.RevisionId, new NodeEdit("Series", bad, Tag.Default)));
            await RefusedAsync(() => H.Documents.LabelAsync(revision, bad));
        }

        Assert.Equal(series.RevisionId, (await H.Snapshots.GetNodeAsync(series.NodeId))!.RevisionId); // still current: nothing was closed
    }

    [Fact]
    public async Task Templates_and_structures_refuse_it_F111()
    {
        H.User.IsServerAdmin = true;
        var blank = BuiltInTemplates.Blank.Structure;
        var made = await H.Templates.CreateAsync("Mine", "", blank);
        foreach (var bad in s_bad)
        {
            await RefusedAsync(() => H.Templates.CreateAsync(bad, "", blank));
            await RefusedAsync(() => H.Templates.UpdateAsync(made.Id, bad, "", blank, made.UpdatedAt));
            await RefusedAsync(() => H.Templates.UpdateAsync(made.Id, "Mine", bad, blank, made.UpdatedAt));

            // In a template's JSON it would be escaped and stored, and then every universe made from it would fail.
            var broken = blank with { Views = [.. blank.Views.Select(v => v with { Name = bad })] };
            Assert.Contains(broken.Validate().Errors, i => i.Code == StructureValidator.Codes.BadText);
        }
    }
}

/// <summary>The one server-only write of typed text that bypasses the change tracker.</summary>
public sealed class UnstorableAdminLabelTests(PostgresServer server) : DataTestBase(server)
{
    [Fact]
    public async Task An_admin_label_that_cannot_be_stored_is_refused_Q12()
    {
        var u = await H.CreateClassicAsync();
        foreach (var bad in new[] { "a\0b", "a\ud83db" })
        {
            var refused = await Assert.ThrowsAsync<DataException>(() => H.Get<SharingService>().SetAdminLabelAsync(u.Id, bad));
            Assert.Equal(DataErrorCode.Invalid, refused.Code);
        }
    }
}
