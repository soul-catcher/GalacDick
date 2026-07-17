namespace Galacdick.Tests;

/// <summary>
/// Random с заранее заданной очередью бросков — для детерминированной проверки
/// контракта порядка бросков GrowthEngine (движок дергает только NextDouble()).
/// Исчерпание очереди — исключение: лишний бросок движка сразу валит тест.
/// Значения не обязаны лежать в [0, 1) — тестам удобно пробивать границы формул.
/// </summary>
public sealed class FakeRandom(params double[] rolls) : Random
{
    private readonly Queue<double> _rolls = new(rolls);

    /// <summary>Сколько бросков осталось — проверяем, что движок съел ровно положенное число.</summary>
    public int Remaining => _rolls.Count;

    public override double NextDouble() =>
        _rolls.Count > 0
            ? _rolls.Dequeue()
            : throw new InvalidOperationException("FakeRandom: очередь пуста — движок сделал лишний NextDouble().");
}
