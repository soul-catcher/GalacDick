using Galacdick.Domain;

namespace Galacdick.Sim;

/// <summary>Итог части 1 «первый год» для одной стратегии. Дни касания — двойные ради цензуры (+∞ = не дошёл).</summary>
public sealed record FirstYearResult(
    double TouchMedian,
    double TouchP25,
    double TouchP75,
    double TouchedShare,
    double DayOneMinCm,
    double DayOneMeanCm,
    double DayOneMaxCm,
    double FallsFirstYearMean);

/// <summary>Итог части 2 «ветеран» для одной стратегии.</summary>
public sealed record VeteranResult(
    double MedianX,
    double P10X,
    double P90X,
    double BeyondShare,
    double TouchesPerYear,
    int DropCount,
    double MeanDrop,
    double MeanDropMonths);

/// <summary>
/// Монте-Карло прогоны чистого GrowthEngine для сверки с acceptance-метриками диздока §7.
/// Полностью детерминированы: игрок i внутри прогона получает new Random(baseSeed + i),
/// движок дёргает только rng.NextDouble() в задокументированном порядке.
/// </summary>
public static class Simulator
{
    /// <summary>x наблюдаемой Вселенной: log10(8.8×10²⁶ м) ≈ 26.944.</summary>
    public const double UniverseLogLength = 26.944;

    /// <summary>«Отвал с высоты» для метрики отката — падение с x выше этого порога.</summary>
    public const double HighFallThreshold = 25.0;

    public const int FirstYearPlayers = 2000;
    public const int FirstYearMaxDays = 1200;
    public const int VeteranPlayers = 800;
    public const int VeteranDays = 3650;
    public const int VeteranBurnIn = 500;

    /// <summary>
    /// Часть 1: свежие игроки меряются каждый день до первого касания Вселенной
    /// (x ≥ 26.944) или лимита в 1200 дней — что раньше.
    /// </summary>
    public static FirstYearResult RunFirstYear(Strategy strategy, GameConfig c, int baseSeed)
    {
        var touchDays = new double[FirstYearPlayers]; // +∞ — не коснулся за лимит
        var dayOneGains = new List<double>(FirstYearPlayers);
        var fallsFirstYear = 0L;

        for (var i = 0; i < FirstYearPlayers; i++)
        {
            var rng = new Random(baseSeed + i);
            var x = c.StartLogLength;
            touchDays[i] = double.PositiveInfinity;

            for (var day = 1; day <= FirstYearMaxDays; day++)
            {
                var result = GrowthEngine.Measure(x, strategy.ChooseMode(x), c, rng);
                x = result.NewLogLength;

                // Прибавка первого дня в сантиметрах — только по обычным (не джекпотным) ростам.
                if (day == 1 && result is MeasurementResult.Growth { Jackpot: false })
                    dayOneGains.Add((Math.Pow(10, x) - Math.Pow(10, c.StartLogLength)) * 100);

                // Отвалы первого игрового года. По правилу остановки игрок, коснувшийся
                // Вселенной раньше дня 365, дальше не мерится — его хвост года в счёт не идёт.
                if (day <= 365 && result is MeasurementResult.Fall)
                    fallsFirstYear++;

                if (x >= UniverseLogLength)
                {
                    touchDays[i] = day;
                    break;
                }
            }
        }

        Array.Sort(touchDays);
        return new(
            TouchMedian: Percentile(touchDays, 50),
            TouchP25: Percentile(touchDays, 25),
            TouchP75: Percentile(touchDays, 75),
            TouchedShare: (double)touchDays.Count(double.IsFinite) / FirstYearPlayers,
            DayOneMinCm: dayOneGains.Min(),
            DayOneMeanCm: dayOneGains.Average(),
            DayOneMaxCm: dayOneGains.Max(),
            FallsFirstYearMean: (double)fallsFirstYear / FirstYearPlayers);
    }

    /// <summary>
    /// Часть 2: долгая жизнь ветерана. Первые VeteranBurnIn дней — прогрев
    /// (выход на стационарный режим), метрики копятся только после него.
    /// </summary>
    public static VeteranResult RunVeteran(Strategy strategy, GameConfig c, int baseSeed)
    {
        var observedDays = VeteranDays - VeteranBurnIn;
        var xs = new double[VeteranPlayers * observedDays]; // x на конец каждого дня после burn-in
        var index = 0;
        var beyondDays = 0L;   // дней с x > beyondUniverseThreshold (28)
        var touches = 0L;      // восходящих касаний Вселенной (с гистерезисом)
        var dropSum = 0.0;     // сумма Drop по отвалам с высоты x > 25
        var dropCount = 0;

        for (var i = 0; i < VeteranPlayers; i++)
        {
            var rng = new Random(baseSeed + i);
            var x = c.StartLogLength;
            var touchArmed = true; // гистерезис: новое касание — только после спуска ниже beyondUniverseReset (26)

            for (var day = 1; day <= VeteranDays; day++)
            {
                var afterBurnIn = day > VeteranBurnIn;
                var result = GrowthEngine.Measure(x, strategy.ChooseMode(x), c, rng);

                if (afterBurnIn && result is MeasurementResult.Fall fall && fall.OldLogLength > HighFallThreshold)
                {
                    dropSum += fall.Drop;
                    dropCount++;
                }

                x = result.NewLogLength;

                // Счётчик касаний ведём с первого дня (чтобы к burn-in состояние было честным),
                // а в метрику попадают только касания после burn-in.
                if (touchArmed && x >= UniverseLogLength)
                {
                    touchArmed = false;
                    if (afterBurnIn) touches++;
                }
                else if (!touchArmed && x < c.BeyondUniverseReset)
                {
                    touchArmed = true;
                }

                if (afterBurnIn)
                {
                    xs[index++] = x;
                    if (x > c.BeyondUniverseThreshold) beyondDays++;
                }
            }
        }

        Array.Sort(xs);
        var playerYears = VeteranPlayers * (observedDays / 365.0);
        var meanDrop = dropCount > 0 ? dropSum / dropCount : double.NaN;
        var meanCalmStep = (c.GrowthRollMin + c.GrowthRollMax) / 2; // ≈ 0.0765 log10/день — средний спокойный шаг
        return new(
            MedianX: Percentile(xs, 50),
            P10X: Percentile(xs, 10),
            P90X: Percentile(xs, 90),
            BeyondShare: (double)beyondDays / xs.Length,
            TouchesPerYear: touches / playerYears,
            DropCount: dropCount,
            MeanDrop: meanDrop,
            MeanDropMonths: meanDrop / meanCalmStep / 30);
    }

    /// <summary>Перцентиль методом ближайшего ранга; массив должен быть отсортирован.</summary>
    private static double Percentile(double[] sorted, double p)
    {
        var rank = (int)Math.Ceiling(p / 100 * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
