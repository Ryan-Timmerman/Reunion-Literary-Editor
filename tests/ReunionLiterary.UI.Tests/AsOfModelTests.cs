using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The time-travel view's rules (F-108, F-103): stepping through the edit timeline and the address.</summary>
public sealed class AsOfModelTests
{
    private static readonly Guid Universe = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0001");

    private static DateTime Utc(int month, int day, int hour, int minute = 0, int second = 0) =>
        new(2026, month, day, hour, minute, second, DateTimeKind.Utc);

    private static EditTimeline Timeline(params DateTime[] times) => new(times, TimeZoneInfo.Utc);

    [Theory]
    [InlineData("universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/as-of", true)]
    [InlineData("universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/as-of?at=2026-12-14T20:29:39Z&node=x", true)]
    [InlineData("/universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/as-of/", true)]
    [InlineData("universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/search", false)]
    [InlineData("universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/view/textLibrary", false)]
    [InlineData("universe/01a2764c-8ce8-7956-bf22-8cc7073e56b9/document/x?next=/as-of", false)]
    [InlineData("", false)]
    public void The_past_state_page_is_recognised_by_its_address_F108_4(string address, bool expected)
    {
        Assert.Equal(expected, AsOfForm.IsAsOfPath(address));
    }

    [Fact]
    public void Previous_and_next_are_the_changes_either_side_F1082()
    {
        var timeline = Timeline(Utc(12, 1, 9), Utc(12, 1, 10), Utc(12, 3, 8));

        Assert.Equal(Utc(12, 1, 9), timeline.Previous(Utc(12, 1, 10))); // strictly before a change
        Assert.Equal(Utc(12, 1, 10), timeline.Previous(Utc(12, 2, 0))); // between two
        Assert.Null(timeline.Previous(Utc(12, 1, 9))); // nothing before the first
        Assert.Equal(Utc(12, 3, 8), timeline.Next(Utc(12, 1, 10)));
        Assert.Equal(Utc(12, 1, 10), timeline.Next(Utc(12, 1, 9, 30)));
        Assert.Null(timeline.Next(Utc(12, 3, 8))); // nothing after the last
    }

    [Fact]
    public void A_time_is_held_between_the_first_and_the_last_change()
    {
        var timeline = Timeline(Utc(12, 1, 9), Utc(12, 3, 8));

        Assert.Equal(Utc(12, 1, 9), timeline.Clamp(Utc(11, 1, 0))); // nothing existed before the first
        Assert.Equal(Utc(12, 3, 8), timeline.Clamp(Utc(12, 25, 0))); // nothing changed after the last
        Assert.Equal(Utc(12, 2, 0), timeline.Clamp(Utc(12, 2, 0)));
        Assert.Equal(Utc(12, 1, 9), timeline.First);
        Assert.Equal(Utc(12, 3, 8), timeline.Last);
    }

    [Fact]
    public void An_empty_timeline_has_no_neighbours_and_clamps_nothing()
    {
        var timeline = Timeline();

        Assert.True(timeline.IsEmpty);
        Assert.Null(timeline.First);
        Assert.Null(timeline.Previous(Utc(12, 1, 9)));
        Assert.Null(timeline.Next(Utc(12, 1, 9)));
        Assert.Equal(Utc(12, 1, 9), timeline.Clamp(Utc(12, 1, 9)));
        Assert.Empty(timeline.Days());
    }

    [Fact]
    public void Days_are_grouped_on_the_viewers_clock_newest_first_with_their_last_change_F1082()
    {
        // 23:30 UTC on the 1st is 01:30 on the 2nd at UTC+2.
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");
        var timeline = new EditTimeline([Utc(12, 1, 9), Utc(12, 1, 23, 30), Utc(12, 2, 6)], zone);

        var days = timeline.Days();

        Assert.Equal([new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)], days.Select(d => d.Day));
        Assert.Equal([2, 1], days.Select(d => d.Changes)); // the 23:30 change belongs to the 2nd, where the viewer is
        Assert.Equal([Utc(12, 2, 6), Utc(12, 1, 9)], days.Select(d => d.LastChange));
    }

    [Fact]
    public void The_address_carries_the_time_view_and_item_and_round_trips_F103()
    {
        var node = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0002");
        var at = new DateTime(2026, 12, 14, 20, 29, 39, DateTimeKind.Utc).AddTicks(1234560);
        var form = new AsOfForm(at, "textLibrary", node);

        var url = form.ToUrl(Universe);

        Assert.Equal($"universe/{Universe:D}/as-of?at=2026-12-14T20%3A29%3A39.123456Z&view=textLibrary&node={node:D}", url);
        var query = Uri.UnescapeDataString(url.Split("at=")[1].Split('&')[0]);
        var again = AsOfForm.FromQuery(query, "textLibrary", node);
        Assert.Equal(at, again.At);
        Assert.Equal(DateTimeKind.Utc, again.At!.Value.Kind);
        Assert.Equal(url, again.ToUrl(Universe));
    }

    [Fact]
    public void Nothing_set_is_a_bare_address_and_an_unreadable_date_is_ignored()
    {
        Assert.Equal($"universe/{Universe:D}/as-of", new AsOfForm(null, null, null).ToUrl(Universe));
        Assert.Null(AsOfForm.FromQuery("not a date", null, null).At);
        Assert.Null(AsOfForm.FromQuery(null, " ", null).ViewKey);
    }

    [Fact]
    public void Changing_the_view_forgets_the_item_but_changing_the_time_keeps_it()
    {
        var node = Guid.NewGuid();
        var form = new AsOfForm(Utc(12, 1, 9), "textLibrary", node);

        Assert.Null(form.WithView("scratchpad").NodeId);
        Assert.Equal("scratchpad", form.WithView("scratchpad").ViewKey);
        Assert.Equal(node, form.WithAt(Utc(12, 2, 9)).NodeId);
        Assert.Equal("textLibrary", form.WithAt(Utc(12, 2, 9)).ViewKey);
    }

    [Fact]
    public void The_date_box_means_the_end_of_the_minute_on_the_viewers_clock_F1083()
    {
        var plus2 = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");

        var at = AsOfForm.FromLocalInput("2026-12-14T14:03", plus2)!.Value;

        Assert.Equal(new DateTime(2026, 12, 14, 12, 3, 59, DateTimeKind.Utc).AddTicks(9_999_999), at); // 14:03:59.9999999 at UTC+2
        Assert.Equal("2026-12-14T14:03", AsOfForm.ToLocalInput(new DateTime(2026, 12, 14, 12, 3, 30, DateTimeKind.Utc), plus2));
        Assert.Null(AsOfForm.FromLocalInput("soon", plus2));
        Assert.Null(AsOfForm.FromLocalInput(null, plus2));
    }
}
