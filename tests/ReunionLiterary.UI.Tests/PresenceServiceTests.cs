using ReunionLiterary.UI.Services;

namespace ReunionLiterary.UI.Tests;

/// <summary>Presence (W-04.3, W-05): who has a document open, and who has unsaved changes in it.</summary>
public class PresenceServiceTests
{
    private static readonly Guid Node = Guid.NewGuid();

    [Fact]
    public void Others_lists_everyone_but_the_asking_page_W04_3()
    {
        var presence = new PresenceService();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        using var a = presence.Join(Node, alice, "Alice");
        using var b = presence.Join(Node, bob, "Bob");

        Assert.Equal(["Bob"], presence.Others(Node, a).Select(e => e.Name));
        Assert.Equal(["Alice"], presence.Others(Node, b).Select(e => e.Name));
        Assert.Empty(presence.Others(Guid.NewGuid(), a));
    }

    [Fact]
    public void The_same_person_in_another_window_is_marked_as_you_W04_3()
    {
        var presence = new PresenceService();
        var alice = Guid.NewGuid();
        using var first = presence.Join(Node, alice, "Alice");
        using var second = presence.Join(Node, alice, "Alice");

        Assert.True(presence.Others(Node, first).Single().IsYou);
    }

    [Fact]
    public void Editing_is_shown_and_leaving_removes_the_visit_and_both_tell_listeners_W04_3()
    {
        var presence = new PresenceService();
        var changed = 0;
        presence.Changed += _ => changed++;
        using var a = presence.Join(Node, Guid.NewGuid(), "Alice");
        var b = presence.Join(Node, Guid.NewGuid(), "Bob");

        a.SetEditing(true);
        a.SetEditing(true); // no change, so no second notice
        Assert.True(presence.Others(Node, b).Single().IsEditing);

        var before = changed;
        b.Dispose();
        Assert.Equal(before + 1, changed);
        Assert.Empty(presence.Others(Node, a));
    }

    [Fact]
    public void People_who_are_editing_are_listed_first_W04_3()
    {
        var presence = new PresenceService();
        using var me = presence.Join(Node, Guid.NewGuid(), "Me");
        using var ann = presence.Join(Node, Guid.NewGuid(), "Ann");
        using var zed = presence.Join(Node, Guid.NewGuid(), "Zed");
        zed.SetEditing(true);

        Assert.Equal(["Zed", "Ann"], presence.Others(Node, me).Select(e => e.Name));
    }
}
