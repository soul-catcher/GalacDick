using System.Globalization;
using Galacdick.Domain;

namespace Galacdick.Tests;

/// <summary>Граница игровых суток: календарный день в таймзоне конфига (Москва, UTC+3).</summary>
public class GameDayTests
{
    private static readonly GameConfig Config = GameConfig.Load();

    [Theory]
    [InlineData("2026-07-17T20:59:59Z", 17)] // 23:59:59 по Москве — ещё 17 июля
    [InlineData("2026-07-17T21:00:00Z", 18)] // 00:00:00 по Москве — уже 18 июля
    public void Today_FlipsExactlyAtMoscowMidnight(string utcNow, int expectedDay)
    {
        var clock = new FakeClock(DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture));

        Assert.Equal(new DateOnly(2026, 7, expectedDay), GameDay.Today(Config, clock));
    }

    [Fact]
    public void Today_UnknownTimeZoneThrows()
    {
        // Битую зону Validate() не пропустит, но GameDay обязан падать и сам, а не молчать
        var broken = Config with { DayBoundaryTimeZone = "Мордор" };

        Assert.Throws<TimeZoneNotFoundException>(
            () => GameDay.Today(broken, new FakeClock(DateTimeOffset.UnixEpoch)));
    }
}
