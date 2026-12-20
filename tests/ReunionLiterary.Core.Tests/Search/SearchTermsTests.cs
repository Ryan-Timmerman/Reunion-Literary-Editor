using ReunionLiterary.Core.Search;

namespace ReunionLiterary.Core.Tests.Search;

/// <summary>How a search box's text becomes a query (F-60, A.8): only words survive, so nothing reaches either database's syntax.</summary>
public class SearchTermsTests
{
    [Theory]
    [InlineData("dragon", new[] { "dragon" })]
    [InlineData("  The  Old DRAGON ", new[] { "the", "old", "dragon" })]
    [InlineData("don't stop", new[] { "don", "t", "stop" })]
    [InlineData("a&b|c!d:e*f", new[] { "a", "b", "c", "d", "e", "f" })]
    [InlineData("\"quoted phrase\" (and) 'more'", new[] { "quoted", "phrase", "and", "more" })]
    [InlineData("café 1984 日本", new[] { "cafe", "1984", "日本" })]
    [InlineData("--; DROP TABLE x", new[] { "drop", "table", "x" })]
    [InlineData("Arnold's treason", new[] { "arnold", "treason" })]
    [InlineData("Washington’S army, the men's s", new[] { "washington", "army", "the", "men", "s" })]
    public void Text_is_split_into_lower_case_words(string text, string[] expected)
    {
        Assert.Equal(expected, SearchTerms.Parse(text).Words);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"()*:&|!")]
    public void Nothing_to_search_for_is_empty(string? text)
    {
        var terms = SearchTerms.Parse(text);

        Assert.True(terms.IsEmpty);
        Assert.Empty(terms.Words);
    }

    [Fact]
    public void The_FTS5_query_quotes_every_word_and_lets_the_last_one_match_longer_words()
    {
        Assert.Equal("\"old\" AND \"drag\"*", SearchTerms.Parse("old drag").ToFts5Query());
        Assert.Equal("\"dragon\"*", SearchTerms.Parse("dragon").ToFts5Query());
    }

    [Fact]
    public void The_tsquery_joins_words_with_and_and_lets_the_last_one_match_longer_words()
    {
        Assert.Equal("'old' & 'drag':*", SearchTerms.Parse("old drag").ToTsQuery());
        Assert.Equal("'dragon':*", SearchTerms.Parse("dragon").ToTsQuery());
    }

    [Fact]
    public void A_word_also_matches_by_its_stem_and_the_last_word_is_a_prefix_of_the_word_as_typed()
    {
        Assert.Equal("(\"dragons\" OR \"dragon\") AND (\"walking\"* OR \"walk\")", SearchTerms.Parse("dragons walking").ToFts5Query());
        Assert.Equal("('dragons' | 'dragon') & ('walking':* | 'walk')", SearchTerms.Parse("dragons walking").ToTsQuery());
    }

    [Fact]
    public void Words_are_limited_in_number_and_length()
    {
        var many = SearchTerms.Parse(string.Join(' ', Enumerable.Range(0, 50).Select(i => $"w{i}")));
        var long1 = SearchTerms.Parse(new string('a', 500));

        Assert.Equal(SearchTerms.MaxWords, many.Words.Count);
        Assert.Equal(SearchText.MaxWordLength, long1.Words.Single().Length);
    }

    [Fact]
    public void A_query_never_contains_a_character_that_is_special_to_either_database()
    {
        var terms = SearchTerms.Parse("'; DROP -- \"x\" * : & | ! ( ) NEAR/3 ^ { }");

        Assert.Equal(["drop", "x", "near", "3"], terms.Words);
        Assert.Equal("\"drop\" AND \"x\" AND \"near\" AND \"3\"*", terms.ToFts5Query());
        Assert.Equal("'drop' & 'x' & 'near' & '3':*", terms.ToTsQuery());
    }
}
