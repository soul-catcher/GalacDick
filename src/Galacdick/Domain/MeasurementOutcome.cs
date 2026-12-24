namespace Galacdick.Domain;

/// <summary>
/// Итог замера или добровольного сброса: результат движка + события уровня игрока.
/// События уровня чата (свержение короля, отвал лидера) детектит вызывающий слой.
/// </summary>
public abstract record MeasurementOutcome
{
    /// <summary>
    /// Вырос. <paramref name="BeyondUniverse"/> — сработало событие «улетел за пределы»
    /// (пересёк порог с взведённым гистерезисом, диздок §5).
    /// <paramref name="NewRecord"/> — обновлён личный рекорд (для фраз, не рейтинг).
    /// На первом подъёме NewRecord истинен почти на каждом росте (рекорд стартует со старта) —
    /// слой фраз должен упоминать рекорд избирательно, например только после первого отвала.
    /// </summary>
    public sealed record Grown(MeasurementResult.Growth Result, bool BeyondUniverse, bool NewRecord)
        : MeasurementOutcome;

    /// <summary>Отвалился. Детали (тяжесть, обнуление) — в <paramref name="Result"/>.</summary>
    public sealed record Fallen(MeasurementResult.Fall Result) : MeasurementOutcome;

    /// <summary>Игрок сам подтвердил возврат к стартовой длине.</summary>
    public sealed record Cut(double OldLogLength, double NewLogLength) : MeasurementOutcome;

    /// <summary>Сегодня уже мерил — состояние не тронуто, фраза из пула кулдауна.</summary>
    public sealed record Cooldown(DateOnly AlreadyMeasuredOn) : MeasurementOutcome;
}
