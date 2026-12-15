using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The year / month / day / time controls make ISO 8601 text and can't make an invalid date.</summary>
public sealed class DateEntryTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("1955", "1955")]
    [InlineData("1955-06", "1955-06")]
    [InlineData("1955-06-12", "1955-06-12")]
    [InlineData("1955-06-12T14:30", "1955-06-12T14:30")]
    [InlineData("1955-06-12T14:30:45", "1955-06-12T14:30:45")]
    [InlineData("1955-06-12T14", "1955-06-12T14:00")]
    [InlineData("not a date", "")]
    public void Entering_what_a_date_says_gives_the_same_ISO_text_back(string text, string expected) =>
        Assert.Equal(expected, DateEntry.From(text).ToText());

    [Fact]
    public void Each_part_waits_for_the_one_before_it()
    {
        var entry = new DateEntry();
        Assert.False(entry.CanPickMonth);

        entry.Year = "1955";
        Assert.True(entry.CanPickMonth);
        Assert.False(entry.CanPickDay);

        entry.Month = 6;
        Assert.True(entry.CanPickDay);
        Assert.False(entry.CanPickTime);

        entry.Day = 12;
        Assert.True(entry.CanPickTime);
    }

    [Fact]
    public void Taking_away_a_part_drops_the_parts_after_it()
    {
        var entry = DateEntry.From("1955-06-12T14:30");

        entry.Month = 0;

        Assert.Equal("1955", entry.ToText());
        Assert.Equal(0, entry.Day);
        Assert.Equal("", entry.Time);
    }

    [Theory]
    [InlineData("2023", 2, 28)]
    [InlineData("2024", 2, 29)]
    [InlineData("1900", 2, 28)]
    [InlineData("2000", 2, 29)]
    [InlineData("1955", 4, 30)]
    [InlineData("1955", 12, 31)]
    public void The_day_choices_follow_the_month_and_leap_years(string year, int month, int days) =>
        Assert.Equal(days, new DateEntry { Year = year, Month = month }.DaysInMonth);

    [Fact]
    public void Changing_to_a_shorter_month_pulls_the_day_back_into_it()
    {
        var entry = DateEntry.From("2023-01-31");

        entry.Month = 2;

        Assert.Equal("2023-02-28", entry.ToText());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("10000")]
    [InlineData("abc")]
    [InlineData("-5")]
    public void A_year_outside_1_to_9999_makes_no_date(string year) => Assert.Equal("", new DateEntry { Year = year, Month = 3 }.ToText());
}
