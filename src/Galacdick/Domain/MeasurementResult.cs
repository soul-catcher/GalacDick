namespace Galacdick.Domain;

/// <summary>Тяжесть отвала — выбирает под-пул фраз (диздок §5).</summary>
public enum FallSeverity
{
    /// <summary>D &lt; 3 — потерял около месяца прогресса.</summary>
    Light,

    /// <summary>3 ≤ D &lt; 6.</summary>
    Heavy,

    /// <summary>D ≥ 6.</summary>
    Catastrophic,

    /// <summary>Упёрся в пол — «до заводских 10 см».</summary>
    Zeroed,
}

/// <summary>
/// Результат одного замера в терминах чистой математики.
/// Все длины — x = log10(метров).
/// </summary>
public abstract record MeasurementResult(double OldLogLength, double NewLogLength)
{
    /// <summary>Изменение в log10-порядках (у отвала отрицательное).</summary>
    public double Delta => NewLogLength - OldLogLength;

    /// <summary>Член вырос. <paramref name="Jackpot"/> — сработал джекпот (Δx ×3).</summary>
    public sealed record Growth(double OldLogLength, double NewLogLength, bool Jackpot)
        : MeasurementResult(OldLogLength, NewLogLength);

    /// <summary>Член отвалился. <paramref name="Drop"/> — полный откат в порядках (до клампа об пол).</summary>
    public sealed record Fall(double OldLogLength, double NewLogLength, double Drop, FallSeverity Severity)
        : MeasurementResult(OldLogLength, NewLogLength)
    {
        public bool Zeroed => Severity == FallSeverity.Zeroed;
    }
}
