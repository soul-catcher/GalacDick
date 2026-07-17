using Galacdick.Domain;

namespace Galacdick.Tests;

/// <summary>Загрузка и валидация Resources/gameconfig.json (канон значений — gamedesign.md §4).</summary>
public class GameConfigTests
{
    [Fact]
    public void Load_ReadsRealConfigAndMatchesCanon()
    {
        // Сам факт загрузки — проверка толерантности к комментариям и висячим запятым в JSON.
        // Пиннинг ВСЕХ констант канона §4 литералами: любая порча gameconfig.json валит тест
        var c = GameConfig.Load();

        Assert.Equal(-1.0, c.StartLogLength);
        Assert.Equal(0.053, c.GrowthRollMin);
        Assert.Equal(0.100, c.GrowthRollMax);
        Assert.Equal(0.006, c.HazardBase);
        Assert.Equal(0.294, c.HazardScale);
        Assert.Equal(29.5, c.HazardMidpoint);
        Assert.Equal(1.3, c.HazardSteepness);
        Assert.Equal(0.95, c.HazardCap);
        Assert.Equal(2.3, c.DropBaseMin);
        Assert.Equal(4.6, c.DropBaseMax);
        Assert.Equal(26.0, c.DropTaxThreshold);
        Assert.Equal(0.7, c.DropTaxMin);
        Assert.Equal(1.4, c.DropTaxMax);
        Assert.Equal(3.0, c.FallHeavyThreshold);
        Assert.Equal(6.0, c.FallCatastrophicThreshold);
        Assert.Equal(3.0, c.JackpotMultiplier);
        Assert.Equal(28.0, c.BeyondUniverseThreshold);
        Assert.Equal(26.0, c.BeyondUniverseReset);
        Assert.Equal("Europe/Moscow", c.DayBoundaryTimeZone);
        Assert.Equal(1.0, c.Modes.Calm.GrowthMult);
        Assert.Equal(1.0, c.Modes.Calm.RiskMult);
        Assert.Equal(0.015, c.Modes.Calm.JackpotChance);
        Assert.Equal(2.0, c.Modes.Risky.GrowthMult);
        Assert.Equal(2.2, c.Modes.Risky.RiskMult);
        Assert.Equal(0.015, c.Modes.Risky.JackpotChance);
        Assert.Equal(3.5, c.Modes.AllIn.GrowthMult);
        Assert.Equal(4.5, c.Modes.AllIn.RiskMult);
        Assert.Equal(0.03, c.Modes.AllIn.JackpotChance);
    }

    [Fact]
    public void Validate_RealConfigDoesNotThrow() =>
        // Load() уже зовёт Validate(), но фиксируем контракт явно
        Assert.Null(Record.Exception(() => GameConfig.Load().Validate()));

    [Fact]
    public void Validate_ThrowsOnCorruptedCopy()
    {
        var c = GameConfig.Load();

        // growthRollMin = 0.2 > growthRollMax = 0.1 — классическая порча «min > max»
        Assert.Throws<InvalidDataException>(() => (c with { GrowthRollMin = 0.2 }).Validate());
        // потолок хазарда обязан быть в (0, 1]
        Assert.Throws<InvalidDataException>(() => (c with { HazardCap = 0.0 }).Validate());
        // налог: min = 2.0 > max = 1.4
        Assert.Throws<InvalidDataException>(() => (c with { DropTaxMin = 2.0 }).Validate());
    }

    [Fact]
    public void Validate_ThrowsOnUnknownTimeZone()
    {
        var c = GameConfig.Load();

        // «Мордор» — не IANA-таймзона: TimeZoneInfo обязан не найти, Validate — упасть
        Assert.Throws<InvalidDataException>(() => (c with { DayBoundaryTimeZone = "Мордор" }).Validate());
    }
}
