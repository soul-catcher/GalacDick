namespace Galacdick.Domain;

/// <summary>Режим замера (push-your-luck): диздок §3.</summary>
public enum MeasurementMode
{
    /// <summary>🍆 Спокойно замерить: рост ×1.0, риск ×1.0.</summary>
    Calm,

    /// <summary>🎲 Рискнуть: рост ×2.0, риск ×2.2.</summary>
    Risky,

    /// <summary>🚀 Всё или ничего: рост ×3.5, риск ×4.5, двойной шанс джекпота.</summary>
    AllIn,
}
