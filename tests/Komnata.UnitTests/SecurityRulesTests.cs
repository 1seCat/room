using Komnata.Domain;
using Xunit;

namespace Komnata.UnitTests;

public sealed class RoomKeyTests
{
    [Fact]
    public void Generate_ReturnsKeyOfExpectedLengthAndAlphabet()
    {
        var key = RoomKey.Generate();

        Assert.Equal(RoomKey.GeneratedLength, key.Length);
        Assert.All(key, symbol => Assert.Contains(symbol, "0123456789ABCDEFGHJKMNPQRSTVWXYZ"));
    }

    [Fact]
    public void Generate_ProducesUniqueKeys()
    {
        var keys = Enumerable.Range(0, 2000).Select(_ => RoomKey.Generate()).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Theory]
    [InlineData("23456-789cd-efghj-kmpqr", "23456789CDEFGHJKMPQR")]
    [InlineData("  abcd efg h  ", "ABCDEFGH")]
    [InlineData("O0Il1L", "001111")]
    [InlineData("abc-def", "ABCDEF")]
    public void Normalize_StripsSeparatorsAndMapsLookAlikeSymbols(string raw, string expected)
    {
        Assert.Equal(expected, RoomKey.Normalize(raw));
    }

    [Theory]
    [InlineData("ABCDEF", true)]
    [InlineData("A", false)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEF", false)]
    [InlineData("ABC DEF", false)]
    [InlineData("ABCDEF@", false)]
    public void IsValid_ChecksLengthAndAlphabet(string normalizedKey, bool expected)
    {
        Assert.Equal(expected, RoomKey.IsValid(normalizedKey));
    }

    [Fact]
    public void Hash_IsDeterministicAndDistinctForDifferentKeys()
    {
        var first = RoomKey.Hash("ABCDEF");
        var second = RoomKey.Hash("ABCDEF");

        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
        Assert.NotEqual(first, RoomKey.Hash("ABCDEG"));
    }

    [Fact]
    public void Format_SplitsGeneratedKeyIntoGroupsOfFive()
    {
        var formatted = RoomKey.Format("ABCDEFGHIJKLMNOPQRST");

        Assert.Equal("ABCDE-FGHIJ-KLMNO-PQRST", formatted);
    }
}

public sealed class LoginRulesTests
{
    [Theory]
    [InlineData("ivan")]
    [InlineData("Иван_123")]
    [InlineData("a.b-c")]
    [InlineData("Пётр")]
    public void IsValid_AcceptsLettersDigitsAndSimplePunctuation(string login)
    {
        Assert.True(LoginRules.IsValid(login));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("ivan ivanov")]
    [InlineData("ivan@ivanov")]
    [InlineData("ivan!")]
    [InlineData("")]
    public void IsValid_RejectsShortOrUnexpectedCharacters(string login)
    {
        Assert.False(LoginRules.IsValid(login));
    }

    [Fact]
    public void NormalizeForComparison_IsCaseInsensitive()
    {
        Assert.Equal(LoginRules.NormalizeForComparison("Ivan"), LoginRules.NormalizeForComparison("IVAN"));
        Assert.Equal(LoginRules.NormalizeForComparison("Иван"), LoginRules.NormalizeForComparison("иван"));
    }

    [Fact]
    public void NormalizeForComparison_UnifiesUnicodeComposition()
    {
        var composed = "café";
        var decomposed = "cafe\u0301";

        Assert.Equal(LoginRules.NormalizeForComparison(composed), LoginRules.NormalizeForComparison(decomposed));
    }
}

public sealed class PasswordRulesTests
{
    [Theory]
    [InlineData("abcdefghijkl", true)] // подряд по алфавиту
    [InlineData("123456789012", true)] // только цифры
    [InlineData("aaaaaaaaaaaa", true)] // одинаковые символы
    [InlineData("qwertyuiopasdfghjk", true)] // клавиатурный ряд
    [InlineData("Pr7$kLm9#xQz!", false)]
    [InlineData("ТёмныйЛес2026!", false)]
    public void IsTrivial_DetectsSimplePatterns(string password, bool expected)
    {
        Assert.Equal(expected, PasswordRules.IsTrivial(password));
    }

    [Fact]
    public void IsValidLength_EnforcesTwelveToHundredTwentyEight()
    {
        Assert.False(PasswordRules.IsValidLength("12345678901"));
        Assert.True(PasswordRules.IsValidLength("123456789012"));
        Assert.True(PasswordRules.IsValidLength(new string('x', 128)));
        Assert.False(PasswordRules.IsValidLength(new string('x', 129)));
        Assert.False(PasswordRules.IsValidLength(null));
    }
}
