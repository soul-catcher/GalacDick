using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>
/// Лестница единиц из боевого units.json (phrases-algorithm.md §5): пины конкретных строк.
/// Культура ru-RU: запятая в дробях, неразрывный пробел (U+00A0) в тысячах.
/// </summary>
public class LengthFormatterTests
{
    private static readonly LengthFormatter Formatter = PhraseCatalog.Load().Formatter;

    [Fact]
    public void Format_TakesLog10OfMeters() =>
        // x = −1 → 0.1 м → крупнейшая единица со значением ≥ 1 — сантиметры
        Assert.Equal("10 см", Formatter.Format(-1.0));

    [Theory]
    [InlineData(2.06e6, "2,06 тыс. км")]                       // запятая в дробной части
    [InlineData(780e3, "780 км")]                              // целые ≥ 100 — без дробей
    [InlineData(9.4607304725808e15, "1 св. год")]              // ровно один световой год
    [InlineData(25.1 * 9.4607304725808e15, "25,1 св. года")]   // дробное → fractional-форма
    [InlineData(8.8e26, "1 наблюдаемая Вселенная")]
    [InlineData(2.4 * 8.8e26, "2,4 наблюдаемой Вселенной")]    // дробь → родительный ед.
    [InlineData(1.7e33, "1,7 омнивёрса")]                      // выдуманные единицы omega
    [InlineData(5e33, "5 омнивёрсов")]
    [InlineData(1352 * 1.495978707e11, "1 352 а.е.")]     // тысячи — через U+00A0
    public void FormatMeters_PinnedStrings(double meters, string expected) =>
        Assert.Equal(expected, Formatter.FormatMeters(meters));

    [Theory]
    // 10^(24.477121254719663 − 28) = 3.0e−4 остатка → потеряно 99.97 %
    [InlineData(28.0, 24.477121254719663, "99,97 %")]
    // 10^(0.6989700043360188 − 1) = 0.5 остатка → потеряно ровно 50 %, без хвоста «,0»
    [InlineData(1.0, 0.6989700043360188, "50 %")]
    // 10^(0 − 10) = 1e−10 остатка → потолок 99.99 %, а не «100 %»
    [InlineData(10.0, 0.0, "99,99 %")]
    // 10^(−1.3010299956639813) = 0.05 остатка → 95.0 %: в диапазоне 90–99.9 один знак
    [InlineData(0.0, -1.3010299956639813, "95,0 %")]
    // 10^(−0.1) = 0.794 остатка → 20.567 % → округление до одного знака
    [InlineData(1.0, 0.9, "20,6 %")]
    public void FormatLostPercent_PinnedStrings(double oldLog, double newLog, string expected) =>
        Assert.Equal(expected, LengthFormatter.FormatLostPercent(oldLog, newLog));
}
