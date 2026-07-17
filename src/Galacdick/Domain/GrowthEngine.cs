namespace Galacdick.Domain;

/// <summary>
/// Чистая математика роста и отвала — .ai/design/growth-algorithm.md.
/// Ни состояния, ни БД: одинаково гоняется ботом, тестами и симулятором.
///
/// Контракт порядка бросков RNG (на нём стоят детерминированные тесты):
///   1) бросок хазарда (отвалился?);
///   рост:  2) бросок джекпота, 3) бросок прироста U(growthRollMin, growthRollMax);
///   отвал: 2) бросок базы U(dropBaseMin, dropBaseMax),
///          3) бросок налога U(dropTaxMin, dropTaxMax) — только если x выше dropTaxThreshold.
/// </summary>
public static class GrowthEngine
{
    /// <summary>Базовый шанс отвала за замер: p(x) = base + scale · σ((x − mid) / steepness).</summary>
    public static double Hazard(double x, GameConfig c) =>
        c.HazardBase + c.HazardScale * Logistic((x - c.HazardMidpoint) / c.HazardSteepness);

    /// <summary>Шанс отвала с учётом режима, не выше hazardCap.</summary>
    public static double EffectiveHazard(double x, MeasurementMode mode, GameConfig c) =>
        Math.Min(Hazard(x, c) * c.For(mode).RiskMult, c.HazardCap);

    public static MeasurementResult Measure(double x, MeasurementMode mode, GameConfig c, Random rng) =>
        rng.NextDouble() < EffectiveHazard(x, mode, c)
            ? RollFall(x, c, rng)
            : RollGrowth(x, mode, c, rng);

    private static MeasurementResult.Growth RollGrowth(double x, MeasurementMode mode, GameConfig c, Random rng)
    {
        var m = c.For(mode);
        var jackpot = rng.NextDouble() < m.JackpotChance;
        var dx = Roll(rng, c.GrowthRollMin, c.GrowthRollMax) * m.GrowthMult;
        if (jackpot) dx *= c.JackpotMultiplier;
        return new(x, x + dx, jackpot);
    }

    private static MeasurementResult.Fall RollFall(double x, GameConfig c, Random rng)
    {
        var drop = Roll(rng, c.DropBaseMin, c.DropBaseMax);
        if (x > c.DropTaxThreshold)
            drop += (x - c.DropTaxThreshold) * Roll(rng, c.DropTaxMin, c.DropTaxMax);

        var newX = Math.Max(x - drop, c.StartLogLength);
        var severity = newX <= c.StartLogLength ? FallSeverity.Zeroed
            : drop >= c.FallCatastrophicThreshold ? FallSeverity.Catastrophic
            : drop >= c.FallHeavyThreshold ? FallSeverity.Heavy
            : FallSeverity.Light;
        return new(x, newX, drop, severity);
    }

    private static double Roll(Random rng, double min, double max) => min + rng.NextDouble() * (max - min);

    private static double Logistic(double t) => 1.0 / (1.0 + Math.Exp(-t));
}
