using System.Globalization;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Tests.Text;

/// <summary>F-45: pages, read time and deltas; F-43.3: "changed" counts case and whether there is whitespace, not how much.</summary>
public class DocumentMetricsTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(350, 1)]
    [InlineData(175, 0.5)]
    [InlineData(4_300, 12.3)]   // 12.28
    public void Pages_are_words_over_350_to_one_decimal_F45_2(int words, double expected) =>
        Assert.Equal(expected, DocumentMetrics.Pages(words));

    [Fact]
    public void Pages_use_the_universes_rate() => Assert.Equal(2, DocumentMetrics.Pages(500, wordsPerPage: 250));

    [Theory]
    [InlineData(0, "< 1 Minute")]
    [InlineData(356, "< 1 Minute")]
    [InlineData(357, "1 Minute")]
    [InlineData(357 * 42, "42 Minutes")]
    [InlineData(357 * 60, "1 Hour")]
    [InlineData((357 * 3 * 60) + (357 * 5), "3 Hours 5 Minutes")]
    [InlineData((357 * 60) + 357, "1 Hour 1 Minute")]
    [InlineData(357 * 24 * 60, "> 1 day. You really should split up this document")]
    public void Read_time_follows_357_words_a_minute_F45_3(int words, string expected) =>
        Assert.Equal(expected, DocumentMetrics.ReadTime(words));

    [Fact]
    public void Read_time_uses_the_universes_speed() => Assert.Equal("2 Minutes", DocumentMetrics.ReadTime(500, wordsPerMinute: 250));

    [Fact]
    public void Deltas_show_their_sign_F45_1()
    {
        var culture = CultureInfo.InvariantCulture;
        Assert.Equal("+250", DocumentMetrics.FormatDelta(250, culture));
        Assert.Equal("-1,200", DocumentMetrics.FormatDelta(-1200, culture));
        Assert.Equal("±0", DocumentMetrics.FormatDelta(0, culture));
        Assert.Equal("+0.5", DocumentMetrics.FormatPagesDelta(0.5, culture));
        Assert.Equal("12,345", DocumentMetrics.FormatWords(12345, culture));
    }

    [Theory]
    [InlineData("<p>Hello world</p>", "<p>Hello world</p>", true)]
    [InlineData("<p>Hello world</p>", "<p>Hello   world</p>\n", true)]      // F-43.3: a run of whitespace is one
    [InlineData("<p>Hello world</p>", "\n<p>Hello  world</p>", true)]  // including a non-breaking space
    [InlineData("<p>Hello world</p>", "<p>Hello worlds</p>", false)]
    [InlineData("<p>a</p>", "<p>a</p><p></p>", false)]
    [InlineData("", "  \n ", true)]
    [InlineData(null, "", true)]
    [InlineData("abc", "ab", false)]
    [InlineData("<p>john</p>", "<p>John</p>", false)]                          // F-43.3: a letter's case is a change
    [InlineData("<p>alot</p>", "<p>a lot</p>", false)]                         // and so is a space added
    [InlineData("<p>every one</p>", "<p>everyone</p>", false)]                 // or removed
    [InlineData("<p>ab</p>", "<p>a b</p>", false)]
    [InlineData("a b", "a  b ", true)]
    public void Same_content_counts_case_and_whether_there_is_whitespace_F43_3(string? a, string? b, bool same)
    {
        Assert.Equal(same, DocumentMetrics.SameContent(a, b));
        Assert.Equal(same, DocumentMetrics.SameContent(b, a));
    }
}
