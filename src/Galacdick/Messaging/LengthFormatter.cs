using System.Globalization;

namespace Galacdick.Messaging;

/// <summary>
/// log10-метры → «2,06 тыс. км» по лестнице units.json (phrases-algorithm.md §5).
/// Правило: самая крупная единица, в которой значение ≥ 1; три значащие цифры; ru-культура.
/// </summary>
public sealed class LengthFormatter
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private readonly IReadOnlyList<UnitEntry> _units; // отсортированы по возрастанию Meters

    public LengthFormatter(IEnumerable<UnitEntry> units)
    {
        _units = [.. units.OrderBy(u => u.Meters)];
        if (_units.Count == 0) throw new InvalidDataException("units.json: лестница единиц пуста");
    }

    public string Format(double logLength) => FormatMeters(Math.Pow(10, logLength));

    public string FormatMeters(double meters)
    {
        var unit = _units.LastOrDefault(u => meters / u.Meters >= 1.0) ?? _units[0];
        var value = meters / unit.Meters;
        var shown = RoundToShown(value);
        return $"{FormatValue(shown)} {RussianPlurals.Select(shown, unit.Forms)}";
    }

    /// <summary>«−99,98 %» без минуса — сколько длины потеряно при отвале.</summary>
    public static string FormatLostPercent(double oldLog, double newLog)
    {
        var lost = (1.0 - Math.Pow(10, newLog - oldLog)) * 100.0;
        var text = lost switch
        {
            >= 99.9 => Math.Min(lost, 99.99).ToString("0.00", Ru),
            >= 90 => lost.ToString("0.0", Ru),
            _ => lost.ToString("0.#", Ru),
        };
        return $"{text} %";
    }

    /// <summary>Округление до трёх значащих цифр — тем же порогом, что и показ.</summary>
    private static double RoundToShown(double v) => v switch
    {
        >= 100 => Math.Round(v),
        >= 10 => Math.Round(v, 1),
        _ => Math.Round(v, 2),
    };

    private static string FormatValue(double shown) => shown switch
    {
        >= 100 => shown.ToString("N0", Ru),
        _ => shown.ToString("0.##", Ru),
    };
}
