using ReunionLiterary.Core.Ordering;

namespace ReunionLiterary.Core.Tests.Ordering;

/// <summary>
/// The test suite of the <c>fractional-indexing</c> npm package (rocicorp, src/test.js, CC0),
/// ported case by case, so <see cref="SortKey"/> matches the reference implementation.
/// Error cases expect the reference's exact error messages.
/// </summary>
public class SortKeyTests
{
    private const string Base10 = "0123456789";
    private const string Base95 =
        " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~";

    private static string Run(Func<string> f)
    {
        try
        {
            return f();
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    [Theory]
    [InlineData(null, null, "a0")]
    [InlineData(null, "a0", "Zz")]
    [InlineData(null, "Zz", "Zy")]
    [InlineData("a0", null, "a1")]
    [InlineData("a1", null, "a2")]
    [InlineData("a0", "a1", "a0V")]
    [InlineData("a1", "a2", "a1V")]
    [InlineData("a0V", "a1", "a0l")]
    [InlineData("Zz", "a0", "ZzV")]
    [InlineData("Zz", "a1", "a0")]
    [InlineData(null, "Y00", "Xzzz")]
    [InlineData("bzz", null, "c000")]
    [InlineData("a0", "a0V", "a0G")]
    [InlineData("a0", "a0G", "a08")]
    [InlineData("b125", "b129", "b127")]
    [InlineData("a0", "a1V", "a1")]
    [InlineData("Zz", "a01", "a0")]
    [InlineData(null, "a0V", "a0")]
    [InlineData(null, "b999", "b99")]
    [InlineData(null, "A00000000000000000000000000", "invalid order key: A00000000000000000000000000")]
    [InlineData(null, "A000000000000000000000000001", "A000000000000000000000000000V")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzy", null, "zzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzz", null, "zzzzzzzzzzzzzzzzzzzzzzzzzzzV")]
    [InlineData("a00", null, "invalid order key: a00")]
    [InlineData("a00", "a1", "invalid order key: a00")]
    [InlineData("0", "1", "invalid order key head: 0")]
    [InlineData("a1", "a0", "a0V")]
    public void Between_default_alphabet(string? a, string? b, string expected) =>
        Assert.Equal(expected, Run(() => SortKey.Between(a, b)));

    [Theory]
    [InlineData(null, null, 5, "50 51 52 53 54")]
    [InlineData("54", null, 10, "55 56 57 58 59 600 601 602 603 604")]
    [InlineData(null, "50", 5, "45 46 47 48 49")]
    [InlineData("50", "52", 20, "501 502 503 5035 504 505 506 507 508 509 51 511 512 513 514 515 516 517 518 519")]
    public void ManyBetween_base10(string? a, string? b, int n, string expected) =>
        Assert.Equal(expected, Run(() => string.Join(' ', SortKey.ManyBetween(a, b, n, Base10, null))));

    [Theory]
    [InlineData("a00", "a01", "a00P")]
    [InlineData("a0/", "a00", "a0/P")]
    [InlineData(null, null, "a ")]
    [InlineData("a ", null, "a!")]
    [InlineData(null, "a ", "Z~")]
    [InlineData("a0 ", "a0!", "invalid order key: a0 ")]
    [InlineData(null, "A                          0", "A                          (")]
    [InlineData("a~", null, "b  ")]
    [InlineData("Z~", null, "a ")]
    [InlineData("b   ", null, "invalid order key: b   ")]
    [InlineData("a0", "a0V", "a0;")]
    [InlineData("a  1", "a  2", "a  1P")]
    [InlineData(null, "A                          ", "invalid order key: A                          ")]
    public void Between_base95(string? a, string? b, string expected) =>
        Assert.Equal(expected, Run(() => SortKey.Between(a, b, Base95, SortKey.Base52Digits)));

    [Theory]
    [InlineData("01", null, null, 8, "10 11 111 1111 11111 111111 1111111 11111111")]
    [InlineData("01", "10", null, 1, "11")]
    [InlineData("01", "10", "11", 1, "101")]
    [InlineData("ΑΒΓΔΕΖΗΘ", null, null, 10, "digits must be single-byte (char code 0-255): ΑΒΓΔΕΖΗΘ")]
    [InlineData("¡¢£¤¥¦", null, null, 6, "¤¡ ¤¢ ¤£ ¤¤ ¤¥ ¤¦")]
    [InlineData(" !#$%&", null, null, 6, "$  $! $# $$ $% $&")]
    [InlineData("0", null, null, 5, "digits must be at least 2 characters in strictly ascending character code order: 0")]
    public void ManyBetween_custom_digits(string digits, string? a, string? b, int n, string expected) =>
        Assert.Equal(expected, Run(() => string.Join(' ', SortKey.ManyBetween(a, b, n, digits, null))));

    [Theory]
    [InlineData(Base10, "ABab", "a0", "a1", "a05")]
    [InlineData(Base10, "ABab", "a9", null, "b00")]
    [InlineData(Base10, "ABab", "b00", null, "b01")]
    [InlineData(Base10, "ABab", "a0", null, "a1")]
    [InlineData(Base10, "ABab", null, "B9", "B8")]
    [InlineData(Base10, "ABab", "c00", null, "invalid order key head: c")]
    [InlineData(Base10, "ABab", "00", "01", "invalid order key head: 0")]
    [InlineData(Base10, Base10, null, null, "50")]
    [InlineData(Base10, Base10, "50", null, "51")]
    [InlineData(Base10, Base10, "59", null, "600")]
    [InlineData(Base10, Base10, null, "50", "49")]
    [InlineData(Base10, Base10, "56", "57", "565")]
    [InlineData("0213456789", "ABab", null, null, "digits must be at least 2 characters in strictly ascending character code order: 0213456789")]
    [InlineData("0", "ABab", null, null, "digits must be at least 2 characters in strictly ascending character code order: 0")]
    [InlineData("0012", "ABab", null, null, "digits must be at least 2 characters in strictly ascending character code order: 0012")]
    [InlineData(Base10, "abc", null, null, "intDigits must be an even number of at least 2 characters in strictly ascending character code order: abc")]
    [InlineData(Base10, "ba", null, null, "intDigits must be an even number of at least 2 characters in strictly ascending character code order: ba")]
    [InlineData(Base10, "", null, null, "intDigits must be an even number of at least 2 characters in strictly ascending character code order: ")]
    [InlineData(Base10, "ΑΒΓΔ", null, null, "intDigits must be single-byte (char code 0-255): ΑΒΓΔ")]
    public void Between_custom_int_digits(string digits, string intDigits, string? a, string? b, string expected) =>
        Assert.Equal(expected, Run(() => SortKey.Between(a, b, digits, intDigits)));

    [Theory]
    [InlineData(null, null)]
    [InlineData("a0", null)]
    [InlineData(null, "a1")]
    [InlineData("a0", "a5")]
    public void ManyBetween_negative_count_throws(string? a, string? b) =>
        Assert.Equal("n must be >= 0: -1", Run(() => string.Join(' ', SortKey.ManyBetween(a, b, -1))));

    [Fact]
    public void Omitted_int_digits_default_to_digits()
    {
        var random = new Random(1);
        var list = new List<string>();
        for (var i = 0; i < 2000; i++)
        {
            var pos = random.Next(list.Count + 1);
            var a = pos > 0 ? list[pos - 1] : null;
            var b = pos < list.Count ? list[pos] : null;
            var withDefault = SortKey.Between(a, b, Base10, null);
            Assert.Equal(withDefault, SortKey.Between(a, b, Base10, Base10));
            list.Insert(pos, withDefault);
        }
    }

    public static TheoryData<string?, string?> OrderingAlphabets => new()
    {
        { null, null },                       // the app's default: base 62 with A-Z/a-z heads
        { Base10, null },
        { " !#$%&", null },
        { "¡¢£¤¥¦", null },
        { SortKey.Base62Digits, null },
        { "01", SortKey.Base52Digits },
        { Base10, Base10 },
    };

    [Theory]
    [MemberData(nameof(OrderingAlphabets))]
    public void Keys_inserted_at_random_positions_stay_ordinally_sorted(string? digits, string? intDigits)
    {
        var random = new Random(1);
        var list = new List<string>();
        for (var i = 0; i < 1000; i++)
        {
            var pos = random.Next(list.Count + 1);
            var a = pos > 0 ? list[pos - 1] : null;
            var b = pos < list.Count ? list[pos] : null;
            var key = SortKey.Between(a, b, digits, intDigits);
            Assert.True(a is null || string.CompareOrdinal(a, key) < 0, $"{a} < {key}");
            Assert.True(b is null || string.CompareOrdinal(key, b) < 0, $"{key} < {b}");
            list.Insert(pos, key);
        }

        Assert.Equal(list.Order(StringComparer.Ordinal), list);
    }

    // ---- The app-facing API ----

    [Fact]
    public void Appending_and_prepending_keep_order()
    {
        var first = SortKey.Between(null, null);
        var last = SortKey.Between(first, null);
        var front = SortKey.Between(null, first);
        var middle = SortKey.Between(first, last);
        Assert.Equal([front, first, middle, last], new[] { last, middle, front, first }.Order(SortKey.Comparer));
    }

    [Fact]
    public void Repeated_inserts_at_the_same_spot_grow_slowly()
    {
        // 100 inserts just after the first item, the worst case for key length.
        var low = SortKey.Between(null, null);
        var high = SortKey.Between(low, null);
        for (var i = 0; i < 100; i++)
        {
            high = SortKey.Between(low, high);
        }

        Assert.InRange(high.Length, 2, 25);
    }

    [Fact]
    public void ManyBetween_returns_distinct_sorted_keys()
    {
        var keys = SortKey.ManyBetween("a0", "a1", 50);
        Assert.Equal(50, keys.Distinct().Count());
        Assert.Equal(keys.Order(SortKey.Comparer), keys);
        Assert.All(keys, k => Assert.True(string.CompareOrdinal("a0", k) < 0 && string.CompareOrdinal(k, "a1") < 0));
    }

    [Theory]
    [InlineData("a0", true)]
    [InlineData("Zz", true)]
    [InlineData("a0V", true)]
    [InlineData("a00", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("A00000000000000000000000000", false)]
    public void IsValid(string? key, bool expected) => Assert.Equal(expected, SortKey.IsValid(key));
}
