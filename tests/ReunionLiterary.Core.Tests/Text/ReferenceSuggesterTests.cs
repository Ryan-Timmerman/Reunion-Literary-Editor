using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Tests.Text;

/// <summary>F-53: auto-suggest references from a document's text.</summary>
public class ReferenceSuggesterTests
{
    private static readonly Guid s_kaladin = Guid.CreateVersion7();
    private static readonly Guid s_shallan = Guid.CreateVersion7();
    private static readonly Guid s_wall = Guid.CreateVersion7();
    private static readonly Guid s_will = Guid.CreateVersion7();

    private static readonly SuggestionCandidate[] s_names =
    [
        new(s_kaladin, "Kaladin Stormblessed"),
        new(s_shallan, "Shallan Davar"),
        new(s_wall, "The Wall"),
        new(s_will, "Will"),
    ];

    [Fact]
    public void The_common_word_list_loads_F53_3()
    {
        var words = ReferenceSuggester.CommonWords;

        Assert.True(words.Count > 200);
        Assert.Contains("the", words);
        Assert.Contains("don't", words);
        Assert.DoesNotContain("wall", words);
        Assert.DoesNotContain("# comment", words);
    }

    [Fact]
    public void A_name_is_suggested_when_one_of_its_words_is_in_the_text()
    {
        var found = ReferenceSuggester.Suggest("Kaladin walked along the wall.", s_names);

        Assert.Equal([s_wall, s_kaladin], found.Select(s => s.NodeId)); // The Wall is a full match: "the" is common, so only "wall" counts
        Assert.True(found[0].IsFullMatch);
        Assert.False(found[1].IsFullMatch);
        Assert.Equal(1, found[1].MatchedWords);
        Assert.Equal(2, found[1].NameWords);
    }

    [Fact]
    public void Names_with_more_of_their_words_in_the_text_come_first()
    {
        var found = ReferenceSuggester.Suggest("Shallan Davar met Kaladin.", s_names);

        Assert.Equal([s_shallan, s_kaladin], found.Select(s => s.NodeId));
    }

    [Fact]
    public void Matching_ignores_case_possessives_and_punctuation()
    {
        var found = ReferenceSuggester.Suggest("“KALADIN’S spear,” said Shallan! (Davar's friend)", s_names);

        Assert.Equal(2, found.Count);
        Assert.True(found.All(f => f.NodeId != s_wall));
    }

    [Fact]
    public void A_name_made_only_of_common_words_is_never_suggested()
    {
        Assert.Empty(ReferenceSuggester.Suggest("I will go and you will come.", s_names));
    }

    [Fact]
    public void Empty_text_suggests_nothing()
    {
        Assert.Empty(ReferenceSuggester.Suggest("", s_names));
        Assert.Empty(ReferenceSuggester.Suggest(null, s_names));
        Assert.Empty(ReferenceSuggester.Suggest("The and of", s_names));
    }

    [Fact]
    public void Tokenizing_keeps_inner_apostrophes_and_cuts_possessives()
    {
        Assert.Equal(["don't", "kaladin", "o'brien", "1984"], ReferenceSuggester.Tokenize("Don't — Kaladin’s O'Brien, 1984 '"));
    }
}
