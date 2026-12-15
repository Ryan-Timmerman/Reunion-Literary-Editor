using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Host.Web;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The small pieces the components rely on: colors, tag shapes, the editor, drags, formats, the loopback check.</summary>
public sealed class ModelHelperTests
{
    private static NodeSnapshot Node(string name = "Ada", string description = "", Tag? tag = null) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), name, description, tag ?? Tag.Default,
        "a0", IsDeleted: false, Guid.CreateVersion7(), DateTime.UtcNow, ValidTo: null, Guid.CreateVersion7());

    [Theory]
    [InlineData("#FF0000", null, "#FF0000")]
    [InlineData("#ffbb6655", null, "#BB6655")] // WPF #AARRGGBB, opaque
    [InlineData("#80BB6655", null, "#BB665580")]
    [InlineData("#FF0000", 0x55, "#FF000055")]
    [InlineData("nonsense", null, "transparent")]
    public void Stored_colors_become_css_A2(string stored, int? alpha, string css) =>
        Assert.Equal(css, CssColors.ToCss(stored, alpha));

    [Fact]
    public void Light_colors_get_dark_text() =>
        Assert.Equal((true, false), (CssColors.IsLight("#FFFFCCBB"), CssColors.IsLight("#000000")));

    [Fact]
    public void Every_tag_shape_has_an_outline_A7()
    {
        Assert.Equal(Tag.SlotCount, TagShapes.All.Count);
        Assert.All(TagShapes.All.Where(s => s != TagShape.Circle), s => Assert.NotNull(TagShapes.Points(s)));
        Assert.Null(TagShapes.Points(TagShape.Circle));
    }

    [Fact]
    public void The_editor_knows_when_Apply_is_needed_F101()
    {
        var editor = new NodeEditor();
        var node = Node("Ada", "A mathematician");
        editor.Load(node);
        Assert.False(editor.IsDirty);

        editor.Name = "Ada Lovelace  ";
        Assert.True(editor.IsDirty);
        Assert.Equal(new NodeEdit("Ada Lovelace", "A mathematician", Tag.Default), editor.ToEdit());

        editor.Name = "   ";
        Assert.False(editor.IsValid);
    }

    [Fact]
    public void A_dirty_editor_keeps_the_users_fields_when_the_node_reloads_W04_6()
    {
        var editor = new NodeEditor();
        var node = Node("Ada");
        editor.Load(node);
        editor.Name = "Mine";

        editor.Refresh(node with { RevisionId = Guid.CreateVersion7(), Name = "Theirs" });
        Assert.Equal("Mine", editor.Name);
        Assert.Equal(node.RevisionId, editor.Node!.RevisionId); // so applying still reports the conflict

        var current = node with { RevisionId = Guid.CreateVersion7(), Name = "Theirs" };
        editor.Rebase(current, "Someone changed this.");
        Assert.Equal("Mine", editor.Name);
        Assert.Equal(current.RevisionId, editor.Node!.RevisionId);
        Assert.Equal("Someone changed this.", editor.Problem);
    }

    [Fact]
    public void A_clean_editor_follows_the_reloaded_node()
    {
        var editor = new NodeEditor();
        var node = Node("Ada");
        editor.Load(node);

        editor.Refresh(node with { Name = "Renamed elsewhere" });

        Assert.Equal("Renamed elsewhere", editor.Name);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Touch_doesnt_start_a_drag_F13()
    {
        var drag = new DragState();

        Assert.False(drag.Start(Node(), "touch"));
        Assert.False(drag.IsDragging);
        Assert.True(drag.Start(Node(), "mouse"));
        Assert.NotNull(drag.End());
        Assert.False(drag.IsDragging);
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(90, "a minute ago")]
    [InlineData(600, "10 minutes ago")]
    [InlineData(3 * 3600, "3 hours ago")]
    [InlineData(30 * 3600, "yesterday")]
    [InlineData(5 * 86400, "5 days ago")]
    public void Times_read_as_how_long_ago(int secondsAgo, string text)
    {
        var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(text, Formats.Ago(now.AddSeconds(-secondsAgo), now, TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData("http://localhost:5180", true)]
    [InlineData("http://127.0.0.1:5180", true)]
    [InlineData("http://[::1]:5180", true)]
    [InlineData("https://LOCALHOST:443/", true)]
    [InlineData("http://0.0.0.0:5180", false)]
    [InlineData("http://[::]:5180", false)]
    [InlineData("http://*:5180", false)]
    [InlineData("http://+:5180", false)]
    [InlineData("http://192.168.1.20:5180", false)]
    [InlineData("http://myserver:5180", false)]
    public void The_web_host_serves_only_this_computer_until_Phase_6(string address, bool loopback) =>
        Assert.Equal(loopback, LoopbackCheck.IsLoopbackOnly(address));

    [Theory]
    [InlineData("127.0.0.1", "localhost", true)]
    [InlineData("::1", "localhost", true)]
    [InlineData("::ffff:127.0.0.1", "127.0.0.1", true)]
    [InlineData("127.0.0.1", "[::1]", true)]
    [InlineData("127.0.0.1", "evil.example", false)] // DNS rebinding: a page's own name pointed at 127.0.0.1
    [InlineData("127.0.0.1", "", false)]
    [InlineData("192.168.1.20", "localhost", false)] // from another computer
    [InlineData(null, "localhost", false)]
    public void Requests_must_come_from_and_name_this_computer(string? remote, string host, bool allowed) =>
        Assert.Equal(allowed, LoopbackCheck.IsAllowed(remote is null ? null : System.Net.IPAddress.Parse(remote), host));
}
