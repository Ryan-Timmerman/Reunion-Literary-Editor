using System.Collections.Concurrent;

namespace ReunionLiterary.Core.Ordering;

/// <summary>
/// Fractional sort keys for ordering siblings (A.6, R-16): <see cref="Between(string?, string?)"/> returns a key that
/// sorts between two others, so moving an item rewrites only that item. Keys use the digits
/// <c>0-9A-Za-z</c> and must be compared <b>ordinally</b> (<see cref="Comparer"/>).
/// </summary>
/// <remarks>
/// A line-by-line port of the <c>fractional-indexing</c> npm package (rocicorp, CC0), based on
/// David Greenspan's "Implementing Fractional Indexing". Its test suite is ported in
/// <c>SortKeyTests</c>, so keys match the reference implementation exactly.
/// A key is an integer part (a head character giving its length, then digits) followed by an
/// optional fraction with no trailing zero.
/// </remarks>
public static class SortKey
{
    /// <summary><c>0-9A-Za-z</c>: the digits used in keys.</summary>
    public const string Base62Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary><c>A-Za-z</c>: the head characters of a key's integer part.</summary>
    public const string Base52Digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>The only correct way to compare keys: ordinal (byte order).</summary>
    public static StringComparer Comparer => StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, byte[]> s_lookups = new();
    private static readonly ConcurrentDictionary<string, bool> s_validDigits = new();
    private static readonly ConcurrentDictionary<string, bool> s_validIntDigits = new();

    /// <summary>
    /// A key between <paramref name="before"/> and <paramref name="after"/>. Null means the start
    /// or end of the list: <c>Between(last, null)</c> appends, <c>Between(null, first)</c> prepends,
    /// <c>Between(null, null)</c> is the first key of an empty list.
    /// </summary>
    /// <exception cref="ArgumentException">A key is malformed.</exception>
    public static string Between(string? before, string? after) => Between(before, after, null, null);

    /// <summary><paramref name="count"/> distinct keys in order, between the two bounds (bulk insert, import).</summary>
    public static IReadOnlyList<string> ManyBetween(string? before, string? after, int count) =>
        ManyBetween(before, after, count, null, null);

    /// <summary>Whether <paramref name="key"/> is a well-formed key.</summary>
    public static bool IsValid(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        try
        {
            ValidateOrderKey(key, Base62Digits, Base52Digits, Lookup(Base52Digits));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // ---- Port of fractional-indexing. Custom alphabets are internal: they exist so the
    // ---- reference test suite can run unchanged.

    internal static string Between(string? a, string? b, string? digits, string? intDigits)
    {
        if (intDigits is not null)
        {
            ValidateIntDigits(intDigits);
        }
        else
        {
            intDigits = digits ?? Base52Digits;
        }

        if (digits is not null)
        {
            ValidateDigits(digits);
        }
        else
        {
            digits = Base62Digits;
        }

        var lookup = Lookup(digits);
        var intLookup = Lookup(intDigits);
        if (a is not null)
        {
            ValidateOrderKey(a, digits, intDigits, intLookup);
        }

        if (b is not null)
        {
            ValidateOrderKey(b, digits, intDigits, intLookup);
        }

        if (a is not null && b is not null && string.CompareOrdinal(a, b) > 0)
        {
            (a, b) = (b, a);
        }

        if (a is null)
        {
            if (b is null)
            {
                return $"{intDigits[intDigits.Length / 2]}{digits[0]}";
            }

            var ib = GetIntegerPart(b, intDigits, intLookup);
            var fb = b[ib.Length..];
            if (IsSmallestInteger(ib, digits, intDigits))
            {
                return ib + Midpoint("", fb, digits, lookup);
            }

            if (string.CompareOrdinal(ib, b) < 0)
            {
                return ib;
            }

            return DecrementInteger(ib, digits, lookup, intDigits, intLookup)
                ?? throw new ArgumentException("cannot decrement any more");
        }

        if (b is null)
        {
            var ia = GetIntegerPart(a, intDigits, intLookup);
            var fa = a[ia.Length..];
            return IncrementInteger(ia, digits, lookup, intDigits, intLookup) ?? ia + Midpoint(fa, null, digits, lookup);
        }

        {
            var ia = GetIntegerPart(a, intDigits, intLookup);
            var fa = a[ia.Length..];
            var ib = GetIntegerPart(b, intDigits, intLookup);
            var fb = b[ib.Length..];
            if (ia == ib)
            {
                return ia + Midpoint(fa, fb, digits, lookup);
            }

            var i = IncrementInteger(ia, digits, lookup, intDigits, intLookup)
                ?? throw new ArgumentException("cannot increment any more");
            return string.CompareOrdinal(i, b) < 0 ? i : ia + Midpoint(fa, null, digits, lookup);
        }
    }

    internal static IReadOnlyList<string> ManyBetween(string? a, string? b, int n, string? digits, string? intDigits)
    {
        if (intDigits is not null)
        {
            ValidateIntDigits(intDigits);
        }
        else
        {
            intDigits = digits ?? Base52Digits;
        }

        if (digits is not null)
        {
            ValidateDigits(digits);
        }
        else
        {
            digits = Base62Digits;
        }

        if (n < 0)
        {
            throw new ArgumentException($"n must be >= 0: {n}");
        }

        if (n == 0)
        {
            return [];
        }

        if (n == 1)
        {
            return [Between(a, b, digits, intDigits)];
        }

        if (b is null)
        {
            var c = Between(a, b, digits, intDigits);
            var result = new List<string>(n) { c };
            for (var i = 0; i < n - 1; i++)
            {
                c = Between(c, b, digits, intDigits);
                result.Add(c);
            }

            return result;
        }

        if (a is null)
        {
            var c = Between(a, b, digits, intDigits);
            var result = new List<string>(n) { c };
            for (var i = 0; i < n - 1; i++)
            {
                c = Between(a, c, digits, intDigits);
                result.Add(c);
            }

            result.Reverse();
            return result;
        }

        var mid = n / 2;
        var middle = Between(a, b, digits, intDigits);
        return [
            .. ManyBetween(a, middle, mid, digits, intDigits),
            middle,
            .. ManyBetween(middle, b, n - mid - 1, digits, intDigits),
        ];
    }

    // `a` may be empty, `b` is null or non-empty; a < b when b isn't null; no trailing zeros.
    private static string Midpoint(string a, string? b, string digits, byte[] lookup)
    {
        var zero = digits[0];
        if (b is not null && string.CompareOrdinal(a, b) >= 0)
        {
            throw new ArgumentException($"{a} >= {b}");
        }

        if ((a.Length > 0 && a[^1] == zero) || (b is { Length: > 0 } && b[^1] == zero))
        {
            throw new ArgumentException("trailing zero");
        }

        if (!string.IsNullOrEmpty(b))
        {
            // Remove the longest common prefix, padding `a` with zeros as we go.
            var n = 0;
            while (n < b.Length && (n < a.Length ? a[n] : zero) == b[n])
            {
                n++;
            }

            if (n > 0)
            {
                return b[..n] + Midpoint(n < a.Length ? a[n..] : "", b[n..], digits, lookup);
            }
        }

        // The first digits (or lack of a digit) differ.
        var digitA = a.Length > 0 ? Index(lookup, a[0]) : 0;
        var digitB = b is not null ? Index(lookup, b[0]) : digits.Length;
        if (digitB - digitA > 1)
        {
            // Math.round(0.5 * (digitA + digitB)) for non-negative integers.
            return digits[(digitA + digitB + 1) / 2].ToString();
        }

        // The first digits are consecutive.
        if (b is { Length: > 1 })
        {
            return b[..1];
        }

        // `b` is null or a single digit: keep a's first digit and go one level deeper.
        return digits[digitA] + Midpoint(a.Length > 0 ? a[1..] : "", null, digits, lookup);
    }

    private static int GetIntegerLength(char head, string intDigits, byte[] intLookup)
    {
        var i = Index(intLookup, head);
        if (intDigits[i] == head)
        {
            var half = intDigits.Length / 2;
            return i < half ? half - i + 1 : i - half + 2;
        }

        throw new ArgumentException($"invalid order key head: {head}");
    }

    private static string GetIntegerPart(string key, string intDigits, byte[] intLookup)
    {
        if (key.Length == 0)
        {
            throw new ArgumentException("invalid order key: ");
        }

        var length = GetIntegerLength(key[0], intDigits, intLookup);
        if (length > key.Length)
        {
            throw new ArgumentException($"invalid order key: {key}");
        }

        return key[..length];
    }

    private static void ValidateOrderKey(string key, string digits, string intDigits, byte[] intLookup)
    {
        if (IsSmallestInteger(key, digits, intDigits))
        {
            throw new ArgumentException($"invalid order key: {key}");
        }

        var integer = GetIntegerPart(key, intDigits, intLookup);
        var fraction = key[integer.Length..];
        if (fraction.Length > 0 && fraction[^1] == digits[0])
        {
            throw new ArgumentException($"invalid order key: {key}");
        }
    }

    private static void ValidateInteger(string x, string intDigits, byte[] intLookup)
    {
        if (x.Length != GetIntegerLength(x[0], intDigits, intLookup))
        {
            throw new ArgumentException($"invalid integer part of order key: {x}");
        }
    }

    // May return null: there is a largest integer.
    private static string? IncrementInteger(string x, string digits, byte[] lookup, string intDigits, byte[] intLookup)
    {
        ValidateInteger(x, intDigits, intLookup);
        var head = x[0];
        var zero = digits[0];
        var trailing = "";
        for (var i = x.Length - 1; i >= 1; i--)
        {
            var d = Index(lookup, x[i]) + 1;
            if (d == digits.Length)
            {
                trailing = zero + trailing;
            }
            else
            {
                return head + x[1..i] + digits[d] + trailing;
            }
        }

        var headIndex = Index(intLookup, head);
        if (headIndex == intDigits.Length - 1)
        {
            return null;
        }

        var h = intDigits[headIndex + 1];
        var lengthDelta = GetIntegerLength(h, intDigits, intLookup) - GetIntegerLength(head, intDigits, intLookup);
        return h + (lengthDelta > 0 ? trailing + zero : lengthDelta < 0 ? Tail(trailing) : trailing);
    }

    // May return null: there is a smallest integer.
    private static string? DecrementInteger(string x, string digits, byte[] lookup, string intDigits, byte[] intLookup)
    {
        ValidateInteger(x, intDigits, intLookup);
        var head = x[0];
        var last = digits[^1];
        var trailing = "";
        for (var i = x.Length - 1; i >= 1; i--)
        {
            var d = Index(lookup, x[i]) - 1;
            if (d == -1)
            {
                trailing = last + trailing;
            }
            else
            {
                return head + x[1..i] + digits[d] + trailing;
            }
        }

        var headIndex = Index(intLookup, head);
        if (headIndex == 0)
        {
            return null;
        }

        var h = intDigits[headIndex - 1];
        var lengthDelta = GetIntegerLength(h, intDigits, intLookup) - GetIntegerLength(head, intDigits, intLookup);
        return h + (lengthDelta > 0 ? trailing + last : lengthDelta < 0 ? Tail(trailing) : trailing);
    }

    private static bool IsSmallestInteger(string key, string digits, string intDigits) =>
        key.Length == 1 + (intDigits.Length / 2)
        && key[0] == intDigits[0]
        && key.AsSpan(1).IndexOfAnyExcept(digits[0]) < 0;

    private static void ValidateDigits(string digits)
    {
        if (s_validDigits.ContainsKey(digits))
        {
            return;
        }

        if (digits.Length < 2 || !IsStrictlyAscending(digits))
        {
            throw new ArgumentException(
                $"digits must be at least 2 characters in strictly ascending character code order: {digits}");
        }

        if (!IsSingleByte(digits))
        {
            throw new ArgumentException($"digits must be single-byte (char code 0-255): {digits}");
        }

        s_validDigits[digits] = true;
    }

    private static void ValidateIntDigits(string intDigits)
    {
        if (s_validIntDigits.ContainsKey(intDigits))
        {
            return;
        }

        if (intDigits.Length < 2 || intDigits.Length % 2 != 0 || !IsStrictlyAscending(intDigits))
        {
            throw new ArgumentException(
                $"intDigits must be an even number of at least 2 characters in strictly ascending character code order: {intDigits}");
        }

        if (!IsSingleByte(intDigits))
        {
            throw new ArgumentException($"intDigits must be single-byte (char code 0-255): {intDigits}");
        }

        s_validIntDigits[intDigits] = true;
    }

    private static bool IsStrictlyAscending(string s)
    {
        for (var i = 1; i < s.Length; i++)
        {
            if (s[i - 1] >= s[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSingleByte(string s) => s.AsSpan().IndexOfAnyExceptInRange('\0', 'ÿ') < 0;

    private static string Tail(string s) => s.Length > 0 ? s[1..] : s;

    // Maps a character to its digit value; unknown characters map to 0, as in the reference.
    private static int Index(byte[] lookup, char c) => c < lookup.Length ? lookup[c] : 0;

    private static byte[] Lookup(string digits) => s_lookups.GetOrAdd(digits, static d =>
    {
        var table = new byte[256];
        for (var i = 0; i < d.Length && d[i] < 256; i++)
        {
            table[d[i]] = (byte)i;
        }

        return table;
    });
}
