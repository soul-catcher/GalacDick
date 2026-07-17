using Galacdick.Domain;

namespace Galacdick.Tests;

/// <summary>
/// Готовые очереди бросков для <see cref="FakeRandom"/> — детерминированное управление x
/// через контракт порядка бросков GrowthEngine (режим Calm: множители ×1.0).
/// FakeRandom не ограничен [0, 1), поэтому доли могут пробивать границы формул —
/// так одним «замером» прыгаем на любые расстояния.
/// </summary>
internal static class Rolls
{
    /// <summary>Гарантированный рост ровно на <paramref name="dx"/> (хазард промахнулся, джекпота нет).</summary>
    public static double[] GrowthBy(GameConfig c, double dx) =>
        [1.0, 1.0, (dx - c.GrowthRollMin) / (c.GrowthRollMax - c.GrowthRollMin)];

    /// <summary>
    /// Гарантированный отвал ровно на <paramref name="drop"/> с высоты <paramref name="x"/>.
    /// Выше dropTaxThreshold движок бросает налог на высоту — зануляем его отрицательной долей.
    /// </summary>
    public static double[] FallBy(GameConfig c, double x, double drop)
    {
        var baseFraction = (drop - c.DropBaseMin) / (c.DropBaseMax - c.DropBaseMin);
        return x > c.DropTaxThreshold
            ? [-1.0, baseFraction, -c.DropTaxMin / (c.DropTaxMax - c.DropTaxMin)]
            : [-1.0, baseFraction];
    }
}
