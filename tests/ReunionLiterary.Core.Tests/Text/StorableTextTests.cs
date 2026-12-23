using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Tests.Text;

public class StorableTextTests
{
    [Fact]
    public void Only_NUL_and_half_surrogate_pairs_cannot_be_stored_A4()
    {
        foreach (var fine in new[] { null, "", "Saga", "é 😀😀", "a\r\n\tb\u0001", "\u202e" })
        {
            Assert.True(StorableText.IsStorable(fine));
            Assert.Equal(fine ?? "", StorableText.Clean(fine ?? ""));
        }

        foreach (var bad in new[] { "a\0b", "a\ud83db", "a\ude00b", "ab\ud83d", "\ude00ab", "a\ud83d\0\ude00b" })
        {
            Assert.False(StorableText.IsStorable(bad));
            Assert.Equal("ab", StorableText.Clean(bad));
        }

        Assert.Equal("😀", StorableText.Clean("\ud83d😀\ude00"));
    }
}
