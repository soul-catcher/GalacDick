namespace Galacdick.Domain;

/// <summary>Игровые сутки: календарный день в таймзоне из конфига (по умолчанию Москва).</summary>
public static class GameDay
{
    public static DateOnly Today(GameConfig config, TimeProvider? clock = null)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(config.DayBoundaryTimeZone);
        var nowUtc = (clock ?? TimeProvider.System).GetUtcNow();
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime);
    }
}
