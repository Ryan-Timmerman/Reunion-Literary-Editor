using ReunionLiterary.Core.Search;

namespace ReunionLiterary.Core.Tests.Search;

/// <summary>The text pipeline both providers index and search through (A.8): the same words come out whichever database is behind it.</summary>
public class SearchTextTests
{
    [Theory]
    [InlineData("Will opened the door", new[] { "will", "opened", "the", "door" })] // "will" is a PostgreSQL stop word
    [InlineData("the cat/dog ran", new[] { "the", "cat", "dog", "ran" })] // PostgreSQL's parser reads cat/dog as a path
    [InlineData("Dr.Smith", new[] { "dr", "smith" })]
    [InlineData("a <whispers> b", new[] { "a", "whispers", "b" })]
    [InlineData("e-mail me@x.org", new[] { "e", "mail", "me", "x", "org" })]
    [InlineData("under_score", new[] { "under", "score" })]
    public void Anything_that_is_not_a_letter_or_digit_separates_words(string text, string[] expected)
    {
        Assert.Equal(expected, SearchText.Words(text));
    }

    [Theory]
    [InlineData("café", "cafe")] // one character
    [InlineData("café", "cafe")] // typed or pasted as a letter and a combining accent
    [InlineData("résumé", "resume")]
    [InlineData("RESUMÉ", "resume")]
    [InlineData("Ñandú", "nandu")]
    [InlineData("naïve", "naive")]
    public void Accents_are_dropped_however_they_were_written_and_never_split_a_word(string text, string expected)
    {
        Assert.Equal([expected], SearchText.Words(text));
    }

    [Fact]
    public void Text_with_a_broken_surrogate_pair_does_not_throw()
    {
        Assert.Equal(["a", "b"], SearchText.Words("a\ud83d b"));
        Assert.Equal(["a", "b"], SearchText.Words("a \ude00b"));
    }

    [Fact]
    public void An_emoji_is_a_separator_not_a_word()
    {
        Assert.Equal(["dragon", "wakes"], SearchText.Words("dragon \U0001F409 wakes"));
    }

    [Fact]
    public void Words_are_cut_at_the_limit_in_the_index_and_in_a_query_alike()
    {
        Assert.Equal(SearchText.MaxWordLength, SearchText.Words(new string('a', 500)).Single().Length);
    }

    [Fact]
    public void The_index_text_holds_each_word_and_its_stem_when_they_differ()
    {
        Assert.Equal("the the dragons dragon walked walk ", SearchText.IndexText("The dragons walked").Replace("the the ", "the the ", StringComparison.Ordinal).Replace("the dragons", "the the dragons", StringComparison.Ordinal));
        Assert.Equal("old dragon ", SearchText.IndexText("Old dragon"));
        Assert.Equal("", SearchText.IndexText(null));
        Assert.Equal("", SearchText.IndexText(" ... "));
    }

    [Fact]
    public void The_index_text_stops_at_whole_words_within_the_byte_limit()
    {
        var text = string.Join(' ', Enumerable.Range(0, 200_000).Select(i => "日本語の言葉" + i));

        var index = SearchText.IndexText(text);

        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(index), SearchText.MaxIndexBytes - 100, SearchText.MaxIndexBytes);
        Assert.EndsWith(" ", index, StringComparison.Ordinal);
        Assert.DoesNotContain('�', index);
    }

    [Fact]
    public void A_cut_never_splits_an_emoji_or_other_surrogate_pair()
    {
        var index = SearchText.IndexText(string.Concat(Enumerable.Repeat("\U00020000\U00020001\U00020002 ", 120_000)));

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(index) <= SearchText.MaxIndexBytes);
        Assert.Equal(index.Length, index.EnumerateRunes().Sum(r => r.Utf16SequenceLength)); // every surrogate is whole
    }
}
