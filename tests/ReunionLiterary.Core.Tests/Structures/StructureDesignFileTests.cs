using System.Text;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Tests.Structures;

/// <summary>Design files (W-14.12): a marker, a version and the blueprint, read as untrusted input.</summary>
public sealed class StructureDesignFileTests
{
    private static StructureBlueprint Blueprint => new()
    {
        Name = "Harbor <b>Street</b>",
        Description = "A detective series",
        Views = [new() { Key = "books", Name = "Books" }, new() { Key = "people", Name = "People", Kind = "list", FilterLinkType = "knows" }],
        ItemTypes =
        [
            new() { Key = "book", Name = "Book", Plural = "Books", View = "books", ManuscriptRole = "manuscript" },
            new() { Key = "scene", Name = "Scene", Plural = "Scenes", HasDocument = true, Dates = "point", NewName = "Untitled" },
            new() { Key = "person", Name = "Person", Plural = "People", View = "people", Color = "#336699", HasDocument = true, CrossReferences = false },
        ],
        Contains = [new() { Parent = "book", Child = "scene", CreateAutomatically = true, CreateLabel = "Add a scene" }],
        LinkTypes = [new() { Key = "knows", Name = "Knows", Forward = "knows", Directional = false, Pairs = [new() { From = "person", To = "person" }] }],
    };

    private static DesignFileResult Read(string json) => StructureDesignFile.Read(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void A_design_read_back_from_its_file_makes_the_same_structure_W_14_12()
    {
        var structure = Blueprint.Build().Structure!;
        Assert.True(structure is not null, string.Join(" ", Blueprint.Build().Errors.Select(i => i.Message)));

        var saved = StructureDesignFile.Write(StructureBlueprint.FromStructure(structure, Blueprint.Name!, Blueprint.Description));
        var read = StructureDesignFile.Read([.. Encoding.UTF8.Preamble, .. saved]); // an editor may add a byte-order mark

        Assert.Empty(read.Problems);
        Assert.Equal((Blueprint.Name, Blueprint.Description), (read.Design!.Name, read.Design.Description));
        Assert.Equal(StructureJson.Serialize(structure), StructureJson.Serialize(read.Structure!));
    }

    [Theory]
    [InlineData("not json {", "isn't readable JSON")]
    [InlineData("[1, 2]", "isn't a Reunion structure design file")]
    [InlineData("""{ "views": [] }""", "isn't a Reunion structure design file")]
    [InlineData("""{ "format": "reunion-template", "version": 1 }""", "isn't a Reunion structure design file")]
    [InlineData("""{ "format": "reunion-structure", "design": {} }""", "isn't a Reunion structure design file")]
    [InlineData("""{ "format": "reunion-structure", "version": 2, "somethingNew": true }""", "newer version")]
    [InlineData("""{ "format": "reunion-structure", "version": 1 }""", "holds no design")]
    [InlineData("""{ "format": "reunion-structure", "version": 1, "design": { "name": "x", "script": "alert(1)" } }""", "expected format")]
    public void Anything_else_is_refused_with_a_clear_message_W_14_12(string json, string expected)
    {
        var read = Read(json);

        Assert.False(read.IsValid);
        Assert.Null(read.Design);
        Assert.Contains(expected, Assert.Single(read.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void An_invalid_design_lists_every_problem_W_14_12()
    {
        var read = Read("""{ "format": "reunion-structure", "version": 1, "design": { "views": [{ "key": "Bad" }] } }""");

        Assert.False(read.IsValid);
        Assert.True(read.Problems.Count >= 2);
    }

    [Fact]
    public async Task A_file_is_read_no_further_than_the_limit_whatever_size_it_claimed_W_14_12()
    {
        using var within = new MemoryStream(new byte[StructureDesignFile.MaxBytes]);
        using var endless = new MemoryStream(new byte[StructureDesignFile.MaxBytes * 4]);

        Assert.Equal(StructureDesignFile.MaxBytes, (await StructureDesignFile.ReadBytesAsync(within, TestContext.Current.CancellationToken))!.Length);
        Assert.Null(await StructureDesignFile.ReadBytesAsync(endless, TestContext.Current.CancellationToken));
        Assert.Equal(StructureDesignFile.MaxBytes + 1, endless.Position);
        Assert.False(StructureDesignFile.Read(new byte[StructureDesignFile.MaxBytes + 1]).IsValid);
    }
}
