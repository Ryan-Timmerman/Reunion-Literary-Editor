using System.Globalization;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// The viewer's time zone (F-108, "Timestamps (UTC)"): everything is stored in UTC and each person reads it on their own clock. These need the
/// machine's time zone data (tzdata on Linux, which the server image installs).
/// </summary>
public sealed class ViewerTimeZoneTests
{
    private static readonly TimeZoneInfo NewYork = Zone("America/New_York");
    private static readonly TimeZoneInfo Tokyo = Zone("Asia/Tokyo");

    private static TimeZoneInfo Zone(string id) => ViewerTimeZones.Find(id) ?? throw new InvalidOperationException($"This machine has no time zone data for {id}.");

    private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("../../etc/passwd")]
    [InlineData("America/New_York/../x")]
    public void An_unknown_or_empty_zone_name_is_no_zone_and_never_throws_F108(string? name) =>
        Assert.Null(ViewerTimeZones.Find(name));

    [Fact]
    public void A_zone_name_round_trips_through_its_saved_IANA_name_F108()
    {
        Assert.Equal("America/New_York", ViewerTimeZones.IdOf(NewYork));
        Assert.Contains(ViewerTimeZones.Choices(), c => c.Id == "Asia/Tokyo");
        Assert.Equal(ViewerTimeZones.Choices().Select(c => c.Id).Distinct(StringComparer.Ordinal).Count(), ViewerTimeZones.Choices().Count);
    }

    [Fact]
    public void Two_viewers_read_the_same_moment_on_their_own_clocks_F108()
    {
        var moment = Utc(2026, 12, 14, 12, 0);

        Assert.Equal("14 Dec 2026 07:00", Formats.LocalDateTime(moment, NewYork));
        Assert.Equal("14 Dec 2026 21:00", Formats.LocalDateTime(moment, Tokyo));
        Assert.Equal("14 Dec 2026 12:00", Formats.LocalDateTime(moment, TimeZoneInfo.Utc));
    }

    [Fact]
    public void The_date_an_old_time_ends_in_is_the_date_on_the_viewers_calendar_F108()
    {
        var now = Utc(2026, 12, 14);
        var old = Utc(2026, 10, 1, 23, 30); // 08:30 on the 2nd in Tokyo, still the 1st in New York

        Assert.Equal("1 Oct 2026", Formats.Ago(old, now, NewYork));
        Assert.Equal("2 Oct 2026", Formats.Ago(old, now, Tokyo));
    }

    [Fact]
    public void Each_session_has_its_own_zone_saved_choice_first_then_the_browsers_then_UTC_F108()
    {
        var first = new SessionState();
        var second = new SessionState();
        Assert.Equal(TimeZoneInfo.Utc.Id, first.TimeZone.Id);

        first.SetDetectedTimeZone(Tokyo);
        Assert.Equal("Asia/Tokyo", ViewerTimeZones.IdOf(first.TimeZone));
        Assert.Equal(TimeZoneInfo.Utc.Id, second.TimeZone.Id); // another circuit is not affected

        first.SetSavedTimeZone("America/New_York");
        Assert.Equal("America/New_York", ViewerTimeZones.IdOf(first.TimeZone)); // the choice beats the browser

        first.SetSavedTimeZone("Mars/Olympus_Mons");
        Assert.Null(first.SavedTimeZoneId); // an unknown name is "automatic", not an error
        Assert.Equal("Asia/Tokyo", ViewerTimeZones.IdOf(first.TimeZone));

        first.SetSavedTimeZone(null);
        first.SetDetectedTimeZone(null);
        Assert.Equal(TimeZoneInfo.Utc.Id, first.TimeZone.Id);
    }

    [Fact]
    public void Changing_the_zone_is_announced_and_setting_the_same_one_is_not_F108()
    {
        var session = new SessionState();
        var raised = 0;
        session.TimeZoneChanged += () => raised++;

        session.SetSavedTimeZone("Asia/Tokyo");
        session.SetSavedTimeZone("Asia/Tokyo");
        session.SetDetectedTimeZone(NewYork); // hidden behind the saved choice

        Assert.Equal(1, raised);
    }

    [Fact]
    public void A_time_the_clocks_skipped_means_the_first_moment_after_the_gap_F1083()
    {
        // 2026-03-08: at 02:00 New York clocks jump to 03:00 (EDT, UTC-4), so 02:30 never happened.
        var at = AsOfForm.FromLocalInput("2026-03-08T02:30", NewYork);

        Assert.Equal(Utc(2026, 3, 8, 7, 0), at); // 03:00 EDT
        Assert.Equal(Utc(2026, 3, 8, 7, 0), ViewerTimeZones.ToUtc(new DateTime(2026, 3, 8, 2, 59, 59, DateTimeKind.Unspecified), NewYork));
    }

    [Fact]
    public void A_time_the_clocks_showed_twice_means_the_later_one_F1083()
    {
        // 2026-11-01: at 02:00 EDT clocks go back to 01:00 EST, so 01:30 happened twice (05:30Z and 06:30Z).
        var local = new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Unspecified);

        Assert.Equal(Utc(2026, 11, 1, 6, 30), ViewerTimeZones.ToUtc(local, NewYork));
        Assert.Equal(Utc(2026, 11, 1, 6, 30).AddMinutes(1).AddTicks(-1), AsOfForm.FromLocalInput("2026-11-01T01:30", NewYork));
    }

    [Theory]
    [InlineData("9999-12-31T23:59", "America/New_York")]
    [InlineData("9999-12-31T23:59", "Asia/Tokyo")]
    [InlineData("9999-12-31T23:59", "UTC")]
    [InlineData("9999-12-31T23:58", "America/New_York")] // past the end once converted to UTC
    [InlineData("0001-01-01T00:00", "Asia/Tokyo")] // before the start once converted to UTC
    public void A_date_the_calendar_cannot_hold_is_refused_not_thrown_on_F1083(string text, string zoneId)
    {
        var zone = zoneId == "UTC" ? TimeZoneInfo.Utc : Zone(zoneId);

        Assert.Null(AsOfForm.FromLocalInput(text, zone));
    }

    [Fact]
    public void The_last_minute_a_zone_can_hold_still_works_and_the_calendars_ends_show_without_throwing_F108()
    {
        Assert.NotNull(AsOfForm.FromLocalInput("9999-12-31T23:58", Tokyo)); // the end of the minute is before the end of the calendar

        Assert.NotEmpty(Formats.LocalDateTime(DateTime.MinValue, NewYork)); // the ends of the calendar are shown (clamped), never thrown on
        Assert.NotEmpty(Formats.LocalDateTime(DateTime.MaxValue, Tokyo));
        Assert.NotEmpty(Formats.Ago(DateTime.MinValue, Utc(2026, 12, 14), Tokyo));
        Assert.Equal("2026-12-14T07:00", AsOfForm.ToLocalInput(Utc(2026, 12, 14, 12, 0), NewYork));
    }

    [Fact]
    public void The_edit_timeline_groups_days_on_the_zone_it_is_given_F1082()
    {
        var times = new[] { Utc(2026, 12, 1, 23, 30), Utc(2026, 12, 2, 6, 0) };

        Assert.Equal([new DateOnly(2026, 12, 2)], new EditTimeline(times, Tokyo).Days().Select(d => d.Day)); // both on the 2nd in Tokyo
        Assert.Equal([new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)], new EditTimeline(times, NewYork).Days().Select(d => d.Day));
    }

    [Fact]
    public void Date_boxes_show_and_read_the_same_clock_in_every_zone_F1083()
    {
        var typed = "2026-12-14T09:15";
        foreach (var zone in new[] { NewYork, Tokyo, TimeZoneInfo.Utc })
        {
            var at = AsOfForm.FromLocalInput(typed, zone)!.Value;
            Assert.Equal(typed, AsOfForm.ToLocalInput(at, zone)); // the end of the minute is still inside it
        }
    }

    [Fact]
    public void Formatting_uses_the_viewers_culture_but_never_the_servers_zone_F108()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("07:00", Formats.LocalTime(Utc(2026, 12, 14, 12, 0), NewYork));
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }
}
