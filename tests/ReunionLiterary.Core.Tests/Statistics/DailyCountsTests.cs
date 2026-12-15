using ReunionLiterary.Core.Statistics;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Tests.Statistics;

/// <summary>Daily counts (F-81, F-18.2) and the CSV they are written as.</summary>
public sealed class DailyCountsTests
{
    private static readonly TimeZoneInfo s_utc = TimeZoneInfo.Utc;
    private static readonly Guid s_root = Guid.CreateVersion7();
    private static readonly Guid s_book = Guid.CreateVersion7();
    private static readonly Guid s_chapter1 = Guid.CreateVersion7();
    private static readonly Guid s_chapter2 = Guid.CreateVersion7();
    private static readonly Guid s_text1 = Guid.CreateVersion7();
    private static readonly Guid s_text2 = Guid.CreateVersion7();
    private static readonly Guid s_plan = Guid.CreateVersion7();
    private static readonly Guid s_person = Guid.CreateVersion7();

    private static readonly StatisticsType s_universeType = new(Guid.CreateVersion7(), "Universe", "Universes", false, ManuscriptRole.None, true, "#000");
    private static readonly StatisticsType s_bookType = new(Guid.CreateVersion7(), "Book", "Books", false, ManuscriptRole.Manuscript, false, "#000");
    private static readonly StatisticsType s_chapterType = new(Guid.CreateVersion7(), "Chapter", "Chapters", false, ManuscriptRole.Chapter, false, "#000");
    private static readonly StatisticsType s_textType = new(Guid.CreateVersion7(), "Story Text", "Story Texts", true, ManuscriptRole.Text, false, "#000");
    private static readonly StatisticsType s_planType = new(Guid.CreateVersion7(), "Planning Document", "Planning Documents", true, ManuscriptRole.None, false, "#000");
    private static readonly StatisticsType s_personType = new(Guid.CreateVersion7(), "Person", "People", false, ManuscriptRole.None, false, "#000");
    private static readonly StatisticsType[] s_types = [s_universeType, s_bookType, s_chapterType, s_textType, s_planType, s_personType];

    private static readonly Dictionary<Guid, Guid> s_typeOf = new()
    {
        [s_root] = s_universeType.Id, [s_book] = s_bookType.Id, [s_chapter1] = s_chapterType.Id, [s_chapter2] = s_chapterType.Id,
        [s_text1] = s_textType.Id, [s_text2] = s_textType.Id, [s_plan] = s_planType.Id, [s_person] = s_personType.Id,
    };

    private static DateTime Day(int day, int hour = 12) => new(2026, 12, day, hour, 0, 0, DateTimeKind.Utc);

    /// <summary>Day 1: book, chapter 1 and its text (10 words). Day 3: chapter 2 and its text (5 words), a person and a plan (3). Day 3, later: the first text grows to 12.</summary>
    private static (NodeChange[] Nodes, DocumentChange[] Docs) History() =>
    (
        [
            new(Day(1, 9), s_root, null, false), new(Day(1, 9), s_book, s_root, false), new(Day(1, 10), s_chapter1, s_book, false),
            new(Day(1, 10), s_text1, s_chapter1, false),
            new(Day(3, 9), s_chapter2, s_book, false), new(Day(3, 9), s_text2, s_chapter2, false),
            new(Day(3, 10), s_person, s_root, false), new(Day(3, 10), s_plan, s_person, false),
        ],
        [
            new(Day(1, 10), s_text1, 10), new(Day(3, 9), s_text2, 5), new(Day(3, 10), s_plan, 3), new(Day(3, 15), s_text1, 12),
        ]);

    [Fact]
    public void There_is_one_row_per_day_with_edits_taken_after_the_last_change_of_the_day_F81()
    {
        var (nodes, docs) = History();

        var table = DailyCounts.Universe(s_types, s_typeOf, nodes, docs, s_utc);

        Assert.Equal([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3)], table.Rows.Select(r => r.Day));
        Assert.Equal(Day(3, 15), table.Rows[1].At);
        Assert.Equal(["Story words", "Plan words", "Total words", "Documents", "Books", "Chapters", "People"], table.Columns);
        Assert.Equal([10, 0, 10, 1, 1, 1, 0], table.Rows[0].Values);
        Assert.Equal([17, 3, 20, 3, 1, 2, 1], table.Rows[1].Values);
    }

    [Fact]
    public void A_deleted_node_stops_counting_and_a_restored_one_counts_again_F81()
    {
        var (nodes, docs) = History();
        NodeChange[] more = [.. nodes, new(Day(4), s_chapter2, s_book, true), new(Day(4), s_text2, s_chapter2, true), new(Day(5), s_chapter2, s_book, false), new(Day(5), s_text2, s_chapter2, false)];

        var table = DailyCounts.Universe(s_types, s_typeOf, more, docs, s_utc);

        Assert.Equal([12, 3, 15, 2, 1, 1, 1], table.Rows.Single(r => r.Day.Day == 4).Values);
        Assert.Equal([17, 3, 20, 3, 1, 2, 1], table.Rows.Single(r => r.Day.Day == 5).Values);
    }

    [Fact]
    public void Days_follow_the_zone_given_so_a_late_edit_belongs_to_the_local_day_F81()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-8), "test", "test");
        NodeChange[] nodes = [new(new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc), s_root, null, false)];

        var table = DailyCounts.Universe(s_types, s_typeOf, nodes, [], zone);

        Assert.Equal(new DateOnly(2026, 12, 1), Assert.Single(table.Rows).Day);
    }

    [Fact]
    public void The_csv_has_a_header_and_a_line_per_day_F81()
    {
        var (nodes, docs) = History();

        var csv = DailyCounts.Universe(s_types, s_typeOf, nodes, docs, s_utc).ToCsv();

        Assert.Equal(
            "Date,Story words,Plan words,Total words,Documents,Books,Chapters,People\r\n2026-12-01,10,0,10,1,1,1,0\r\n2026-12-03,17,3,20,3,1,2,1\r\n",
            csv);
    }

    [Fact]
    public void An_element_has_a_column_per_child_with_the_story_words_below_it_F18_2()
    {
        var (nodes, docs) = History();
        var names = new Dictionary<Guid, string> { [s_chapter1] = "One", [s_chapter2] = "Two" };

        var table = DailyCounts.Element(s_book, s_types, s_typeOf, names, nodes, docs, s_utc);

        Assert.Equal(["One", "Two", "Documents of its own", "Total story words"], table.Columns);
        Assert.Equal([10, 0, 0, 10], table.Rows[0].Values);
        Assert.Equal([12, 5, 0, 17], table.Rows[1].Values);
    }

    [Fact]
    public void A_child_that_is_gone_keeps_its_column_with_zero_and_equal_names_are_told_apart_F18_2()
    {
        var (nodes, docs) = History();
        NodeChange[] more = [.. nodes, new(Day(4), s_chapter2, s_book, true), new(Day(4), s_text2, s_chapter2, true)];
        var names = new Dictionary<Guid, string> { [s_chapter1] = "Same", [s_chapter2] = "Same" };

        var table = DailyCounts.Element(s_book, s_types, s_typeOf, names, more, docs, s_utc);

        Assert.Equal(["Same", "Same (2)", "Documents of its own", "Total story words"], table.Columns);
        Assert.Equal([12, 0, 0, 12], table.Rows[^1].Values);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("-5", "'-5")]
    [InlineData("@x", "'@x")]
    [InlineData("", "")]
    public void Text_cells_are_quoted_and_a_formula_is_defused(string value, string expected) => Assert.Equal(expected, Csv.Text(value));
}
