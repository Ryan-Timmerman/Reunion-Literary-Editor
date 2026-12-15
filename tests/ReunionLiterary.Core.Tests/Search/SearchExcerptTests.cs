using ReunionLiterary.Core.Search;

namespace ReunionLiterary.Core.Tests.Search;

/// <summary>The piece of a document shown under a hit (F-60.2), cut in C# so it works without reading content in SQL (A.13).</summary>
public class SearchExcerptTests
{
    private static string Joined(SearchExcerpt excerpt) => string.Concat(excerpt.Parts.Select(p => p.Text));

    private static string[] Matches(SearchExcerpt excerpt) => [.. excerpt.Parts.Where(p => p.IsMatch).Select(p => p.Text)];

    [Fact]
    public void A_short_text_is_shown_whole_with_the_matches_marked()
    {
        var excerpt = SearchExcerpt.Build("The old dragon slept.", ["dragon"]);

        Assert.Equal("The old dragon slept.", Joined(excerpt));
        Assert.Equal(["dragon"], Matches(excerpt));
        Assert.False(excerpt.CutAtStart);
        Assert.False(excerpt.CutAtEnd);
    }

    [Fact]
    public void Matching_ignores_case_and_keeps_the_texts_own_spelling()
    {
        var excerpt = SearchExcerpt.Build("DRAGON and Dragon and dragon", ["dragon"]);

        Assert.Equal(["DRAGON", "Dragon", "dragon"], Matches(excerpt));
    }

    [Fact]
    public void A_match_has_to_start_a_word()
    {
        var excerpt = SearchExcerpt.Build("A drag race and a dragon", ["rag"]);

        Assert.Empty(Matches(excerpt));
    }

    [Fact]
    public void A_typed_prefix_marks_the_start_of_longer_words()
    {
        var excerpt = SearchExcerpt.Build("Dragons everywhere", ["drag"]);

        Assert.Equal(["Drag"], Matches(excerpt));
    }

    [Fact]
    public void A_common_ending_is_tried_without_so_a_stemmed_hit_is_still_marked()
    {
        var excerpt = SearchExcerpt.Build("She was walking home", ["walked"]);

        Assert.Equal(["walk"], Matches(excerpt));
    }

    [Fact]
    public void A_long_text_is_cut_around_the_first_match_at_word_boundaries()
    {
        var text = string.Join(' ', Enumerable.Repeat("filler", 200)) + " the dragon appears " + string.Join(' ', Enumerable.Repeat("after", 200));

        var excerpt = SearchExcerpt.Build(text, ["dragon"], length: 100);

        Assert.True(excerpt.CutAtStart);
        Assert.True(excerpt.CutAtEnd);
        Assert.Equal(["dragon"], Matches(excerpt));
        Assert.InRange(Joined(excerpt).Length, 90, 140);
        Assert.StartsWith("filler", Joined(excerpt), StringComparison.Ordinal);
        Assert.EndsWith("after", Joined(excerpt), StringComparison.Ordinal);
    }

    [Fact]
    public void With_no_match_the_start_of_the_text_is_shown()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 200));

        var excerpt = SearchExcerpt.Build(text, ["dragon"], length: 50);

        Assert.False(excerpt.CutAtStart);
        Assert.True(excerpt.CutAtEnd);
        Assert.Empty(Matches(excerpt));
    }

    [Fact]
    public void Line_breaks_become_spaces()
    {
        var excerpt = SearchExcerpt.Build("one\ntwo\r\nthree", ["two"]);

        Assert.Equal("one two  three", Joined(excerpt));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void No_text_gives_an_empty_excerpt(string? text)
    {
        var excerpt = SearchExcerpt.Build(text, ["a"]);

        Assert.Empty(excerpt.Parts);
    }
}
