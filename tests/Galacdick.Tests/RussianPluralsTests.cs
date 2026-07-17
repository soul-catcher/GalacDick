using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>Правила русских числительных: one/few/many и дробная форма (fractional → few).</summary>
public class RussianPluralsTests
{
    private static readonly PluralForms Forms =
        new() { One = "one", Few = "few", Many = "many", Fractional = "frac" };

    private static readonly PluralForms NoFractional =
        new() { One = "one", Few = "few", Many = "many" };

    [Theory]
    [InlineData(1, "one")]
    [InlineData(2, "few")]
    [InlineData(4, "few")]
    [InlineData(5, "many")]
    [InlineData(11, "many")] // 11–14 — всегда many, приоритетнее последней цифры
    [InlineData(12, "many")]
    [InlineData(14, "many")]
    [InlineData(21, "one")]
    [InlineData(22, "few")]
    [InlineData(100, "many")]
    [InlineData(111, "many")] // 111 % 100 = 11 → many, а не one
    [InlineData(121, "one")]  // 121 % 100 = 21 → обычное правило последней цифры
    [InlineData(0, "many")]
    public void Select_Integer_FollowsRussianRules(long count, string expected) =>
        Assert.Equal(expected, RussianPlurals.Select(count, Forms));

    [Fact]
    public void Select_Fractional_UsesFractionalForm() =>
        Assert.Equal("frac", RussianPlurals.Select(2.5, Forms));

    [Fact]
    public void Select_Fractional_FallsBackToFewWithoutFractional() =>
        Assert.Equal("few", RussianPlurals.Select(2.5, NoFractional));

    [Fact]
    public void Select_WholeDouble_UsesIntegerRules()
    {
        Assert.Equal("few", RussianPlurals.Select(2.0, Forms));
        Assert.Equal("one", RussianPlurals.Select(21.0, Forms));
        Assert.Equal("many", RussianPlurals.Select(111.0, Forms));
    }
}
