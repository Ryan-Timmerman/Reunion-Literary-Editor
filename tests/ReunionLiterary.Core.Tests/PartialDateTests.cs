using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Tests;

/// <summary>The dates of a timed relationship: a year, a month or a day, as far as the family knows.</summary>
public sealed class PartialDateTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("1955", true)]
    [InlineData("1955-06", true)]
    [InlineData("1955-06-12", true)]
    [InlineData("2024-02-29", true)]
    [InlineData("2023-02-29", false)]
    [InlineData("1955-13", false)]
    [InlineData("1955-6", false)]
    [InlineData("55", false)]
    [InlineData("0000", false)]
    [InlineData("June 1955", false)]
    [InlineData("1955-06-12-01", false)]
    [InlineData("-1955", false)]
    [InlineData("1955-06-12T14", true)]
    [InlineData("1955-06-12T14:30", true)]
    [InlineData("1955-06-12T14:30:45", true)]
    [InlineData("1955-06-12T24:00", false)]
    [InlineData("1955-06-12T14:60", false)]
    [InlineData("1955-06-12T14:30:60", false)]
    [InlineData("1955-06-12T1", false)]
    [InlineData("1955-06T14:30", false)]
    [InlineData("1955T14", false)]
    [InlineData("1955-06-12T14:30Z", false)]
    [InlineData("1955-06-12 14:30", false)]
    [InlineData("1955-06-12T", false)]
    [InlineData("19550612", false)]
    public void Dates_are_a_year_a_month_or_a_day_and_empty_means_unknown(string text, bool valid) =>
        Assert.Equal(valid, PartialDate.IsValid(text));

    [Theory]
    [InlineData("1960", "1955", true)]
    [InlineData("1955", "1960", false)]
    [InlineData("1955-06", "1955", false)]
    [InlineData("1955", "1955-06", false)]
    [InlineData("1955-07", "1955-06-30", true)]
    [InlineData("1955-06-12T14:30", "1955-06-12T09:15", true)]
    [InlineData("1955-06-12T09:15", "1955-06-12T14:30", false)]
    [InlineData("1955-06-12", "1955-06-12T09:15", false)]
    [InlineData("1955-06-12T14", "1955-06-12T14:30", false)]
    [InlineData("", "1955", false)]
    [InlineData("1955", "", false)]
    public void A_start_is_after_an_end_only_when_what_both_say_disagrees(string start, string end, bool after) =>
        Assert.Equal(after, PartialDate.IsAfter(start, end));

    [Theory]
    [InlineData("1955", "1980", "1955 – 1980")]
    [InlineData("1955", "", "1955 –")]
    [InlineData("", "1980", "– 1980")]
    [InlineData("", "", "")]
    [InlineData("1775-04-19", "1775-04-19", "1775-04-19")] // the same day: one date
    public void A_period_reads_naturally(string start, string end, string text) => Assert.Equal(text, PartialDate.Describe(start, end));

    [Fact]
    public void Parts_are_written_back_as_the_same_canonical_ISO_text()
    {
        foreach (var text in new[] { "0042", "1955", "1955-06", "1955-06-12", "1955-06-12T04", "1955-06-12T04:05", "1955-06-12T04:05:06" })
        {
            Assert.True(PartialDate.TryParse(text, out var parts));
            Assert.Equal(text, parts.ToString());
        }
    }

    [Fact]
    public void ISO_text_sorts_chronologically_as_plain_ordinal_text()
    {
        string[] chronological = ["0999-12-31", "1955-06-12T09:15", "1955-06-12T14:30:45", "1955-06-13", "1956-01-01T00:00"];

        Assert.Equal(chronological, chronological.Reverse().Order(StringComparer.Ordinal));
    }
}
