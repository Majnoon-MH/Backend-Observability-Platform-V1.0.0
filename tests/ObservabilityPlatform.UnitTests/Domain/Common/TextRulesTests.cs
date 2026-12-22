using System.Text;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.UnitTests.Domain.Common;

public sealed class TextRulesTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(" a b ", "a b")]
    public void TrimToNull_TrimsAndTurnsBlankIntoNull(string? value, string? expected) =>
        TextRules.TrimToNull(value).ShouldBe(expected);

    [Fact]
    public void Truncate_ShortValue_IsUnchanged() => TextRules.Truncate("abc", 3).ShouldBe("abc");

    [Fact]
    public void Truncate_LongValue_EndsWithEllipsis()
    {
        var cut = TextRules.Truncate("abcdef", 4);

        cut.ShouldBe("abc…");
        cut.Length.ShouldBe(4);
    }

    [Fact]
    public void Truncate_InvalidArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => TextRules.Truncate(null!, 3));
        Should.Throw<ArgumentOutOfRangeException>(() => TextRules.Truncate("abc", 0));
    }

    [Theory]
    [InlineData("plain", false)]
    [InlineData("tab\there", true)]
    [InlineData("new\nline", true)]
    [InlineData("nul\0", true)]
    public void HasControlCharacters_DetectsThem(string value, bool expected) =>
        TextRules.HasControlCharacters(value).ShouldBe(expected);

    [Fact]
    public void HasControlCharacters_Null_Throws() =>
        Should.Throw<ArgumentNullException>(() => TextRules.HasControlCharacters(null!));

    [Theory]
    [InlineData("abcdef", 3, "abc")]
    [InlineData("abc", 3, "abc")]
    [InlineData("abc", 0, "")]
    public void Cut_KeepsAtMostMaxLength(string value, int maxLength, string expected) =>
        TextRules.Cut(value, maxLength).ShouldBe(expected);

    [Fact]
    public void Cut_InsideASurrogatePair_DropsTheWholePair()
    {
        TextRules.Cut("a\U0001F600b", 2).ShouldBe("a");
        TextRules.Cut("a\U0001F600b", 3).ShouldBe("a\U0001F600");
    }

    [Fact]
    public void Cut_InvalidArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => TextRules.Cut(null!, 3));
        Should.Throw<ArgumentOutOfRangeException>(() => TextRules.Cut("abc", -1));
    }

    [Fact]
    public void Truncate_InsideASurrogatePair_DropsTheWholePair() =>
        TextRules.Truncate("ab\U0001F600cd", 4).ShouldBe("ab…");

    [Fact]
    public void ToStorable_ReplacesNulAndLoneSurrogates()
    {
        // Lone surrogates can't be theory data (test cases are serialized as UTF-8), hence one table here.
        (string Value, string Expected)[] cases =
        [
            ("plain", "plain"),
            ("nul\0inside", "nul\uFFFDinside"),
            ("pair \U0001F600 kept", "pair \U0001F600 kept"),
            ("lone \uD800 high", "lone \uFFFD high"),
            ("lone \uDC00 low", "lone \uFFFD low"),
            ("reversed \uDE00\uD83D", "reversed \uFFFD\uFFFD"),
            ("ends high \uD83D", "ends high \uFFFD"),
            ("\0", "\uFFFD"),
            ("\0 pair \U0001F600 kept", "\uFFFD pair \U0001F600 kept"),
        ];

        foreach (var (value, expected) in cases)
        {
            TextRules.ToStorable(value).ShouldBe(expected);
            TextRules.IsStorable(value).ShouldBe(value == expected);
        }
    }

    [Fact]
    public void ToStorable_NullStaysNull_AndStorableTextIsReturnedAsIs()
    {
        const string storable = "plain \U0001F600";

        TextRules.ToStorable(null).ShouldBeNull();
        TextRules.ToStorable(storable).ShouldBeSameAs(storable);
    }

    [Fact]
    public void IsStorable_Null_Throws() => Should.Throw<ArgumentNullException>(() => TextRules.IsStorable(null!));

    [Fact]
    public void ToStorable_AnyText_BecomesValidUtf16WithoutNul_KeepingLengthAndEveryValidCharacter() =>
        PropertyCheck.ForAll(seed: 5101, random => random.Chars(Alphabet, 0, 40), value =>
        {
            var storable = TextRules.ToStorable(value)!;

            TextRules.IsStorable(storable).ShouldBeTrue();
            storable.ShouldNotContain('\0');
            Should.NotThrow(() => StrictUtf8.GetBytes(storable));
            storable.Length.ShouldBe(value.Length);
            TextRules.ToStorable(storable).ShouldBe(storable);
            for (var index = 0; index < value.Length; index++)
            {
                if (storable[index] != value[index])
                {
                    storable[index].ShouldBe(TextRules.Replacement);
                }
            }
        });

    [Fact]
    public void CutAndTruncate_AnyStorableText_StayStorableAndWithinTheLimit() =>
        PropertyCheck.ForAll(
            seed: 5102,
            random =>
            {
                var value = TextRules.ToStorable(random.Chars(Alphabet, 0, 40))!;
                return (Value: value, MaxLength: random.Next(1, value.Length + 3));
            },
            input =>
            {
                var cut = TextRules.Cut(input.Value, input.MaxLength);
                var truncated = TextRules.Truncate(input.Value, input.MaxLength);

                Should.NotThrow(() => StrictUtf8.GetBytes(cut));
                Should.NotThrow(() => StrictUtf8.GetBytes(truncated));
                cut.Length.ShouldBeLessThanOrEqualTo(input.MaxLength);
                truncated.Length.ShouldBeLessThanOrEqualTo(input.MaxLength);
                input.Value.StartsWith(cut, StringComparison.Ordinal).ShouldBeTrue();
                if (input.Value.Length > input.MaxLength)
                {
                    cut.Length.ShouldBeGreaterThanOrEqualTo(input.MaxLength - 1);
                    truncated.ShouldEndWith("…");
                }
                else
                {
                    cut.ShouldBe(input.Value);
                    truncated.ShouldBe(input.Value);
                }
            });

    // Letters, an accent, a space, NUL and both surrogate halves, so pairs and lone halves both occur.
    private const string Alphabet = "aZ \u00E9\0\uD83D\uDE00";

    // Throws on invalid UTF-16, like the PostgreSQL driver when it sends text.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}
