using Galacdick.Domain;

namespace Galacdick.Sim;

/// <summary>Стратегия игрока: каким режимом мерить в зависимости от текущего x.</summary>
public enum Strategy
{
    /// <summary>Всегда 🍆 — осторожный.</summary>
    Calm,

    /// <summary>Всегда 🎲.</summary>
    Risky,

    /// <summary>Всегда 🚀 — безумец, даже у стены.</summary>
    AllIn,

    /// <summary>Разумная игра: внизу риск почти бесплатный — 🚀, на подходе к стене 🎲, у стены 🍆.</summary>
    Smart,
}

public static class StrategyExtensions
{
    /// <summary>Режим замера на сегодня по стратегии и текущему x.</summary>
    public static MeasurementMode ChooseMode(this Strategy strategy, double x) => strategy switch
    {
        Strategy.Calm => MeasurementMode.Calm,
        Strategy.Risky => MeasurementMode.Risky,
        Strategy.AllIn => MeasurementMode.AllIn,
        Strategy.Smart => x < 20 ? MeasurementMode.AllIn
            : x < 24 ? MeasurementMode.Risky
            : MeasurementMode.Calm,
        _ => throw new ArgumentOutOfRangeException(nameof(strategy), strategy, null),
    };

    /// <summary>Имя стратегии для таблицы отчёта.</summary>
    public static string Title(this Strategy strategy) => strategy.ToString().ToLowerInvariant();
}
