using ReunionLiterary.Core.Search;

namespace ReunionLiterary.Core.Tests.Search;

/// <summary>The stemmer both providers index with (A.8). Pinned to the published examples of Porter's algorithm.</summary>
public class PorterStemmerTests
{
    [Theory]
    [InlineData("caresses", "caress")]
    [InlineData("ponies", "poni")]
    [InlineData("ties", "ti")]
    [InlineData("caress", "caress")]
    [InlineData("cats", "cat")]
    [InlineData("feed", "feed")]
    [InlineData("agreed", "agre")]
    [InlineData("plastered", "plaster")]
    [InlineData("bled", "bled")]
    [InlineData("motoring", "motor")]
    [InlineData("sing", "sing")]
    [InlineData("conflated", "conflat")]
    [InlineData("troubled", "troubl")]
    [InlineData("sized", "size")]
    [InlineData("hopping", "hop")]
    [InlineData("tanned", "tan")]
    [InlineData("falling", "fall")]
    [InlineData("hissing", "hiss")]
    [InlineData("fizzed", "fizz")]
    [InlineData("failing", "fail")]
    [InlineData("filing", "file")]
    [InlineData("happy", "happi")]
    [InlineData("sky", "sky")]
    [InlineData("relational", "relat")]
    [InlineData("conditional", "condit")]
    [InlineData("rational", "ration")]
    [InlineData("generalization", "gener")]
    [InlineData("oscillators", "oscil")]
    public void Published_examples(string word, string stem)
    {
        Assert.Equal(stem, PorterStemmer.Stem(word));
    }

    [Theory]
    [InlineData("walking", "walk")]
    [InlineData("walked", "walk")]
    [InlineData("walks", "walk")]
    [InlineData("dragons", "dragon")]
    [InlineData("dragon", "dragon")]
    [InlineData("will", "will")]
    public void Inflections_of_a_word_share_a_stem(string word, string stem)
    {
        Assert.Equal(stem, PorterStemmer.Stem(word));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("is")]
    [InlineData("1984")]
    [InlineData("日本語")]
    [InlineData("naïve")]
    public void Short_words_and_anything_but_plain_letters_are_left_alone(string word)
    {
        Assert.Equal(word, PorterStemmer.Stem(word));
    }

    [Fact]
    public void A_stem_is_never_empty()
    {
        foreach (var word in new[] { "ing", "ed", "ies", "ses", "sss", "eed", "ous", "ive", "ion", "ize", "ate", "ness", "ful" })
        {
            Assert.NotEmpty(PorterStemmer.Stem(word));
        }
    }
}
