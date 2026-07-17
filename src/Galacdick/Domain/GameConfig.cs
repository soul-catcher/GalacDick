using System.Text.Json;

namespace Galacdick.Domain;

/// <summary>Множители одного режима замера (диздок §3).</summary>
public sealed record ModeConfig
{
    public required double GrowthMult { get; init; }
    public required double RiskMult { get; init; }
    public required double JackpotChance { get; init; }
}

public sealed record ModesConfig
{
    public required ModeConfig Calm { get; init; }
    public required ModeConfig Risky { get; init; }
    public required ModeConfig AllIn { get; init; }
}

/// <summary>
/// Все игровые коэффициенты. Канон значений — .ai/design/gamedesign.md §4;
/// файл Resources/gameconfig.json обязан совпадать с каноном (менять синхронно).
/// </summary>
public sealed record GameConfig
{
    public required double StartLogLength { get; init; }
    public required double GrowthRollMin { get; init; }
    public required double GrowthRollMax { get; init; }
    public required double HazardBase { get; init; }
    public required double HazardScale { get; init; }
    public required double HazardMidpoint { get; init; }
    public required double HazardSteepness { get; init; }
    public required double HazardCap { get; init; }
    public required double DropBaseMin { get; init; }
    public required double DropBaseMax { get; init; }
    public required double DropTaxThreshold { get; init; }
    public required double DropTaxMin { get; init; }
    public required double DropTaxMax { get; init; }
    public required double FallHeavyThreshold { get; init; }
    public required double FallCatastrophicThreshold { get; init; }
    public required double JackpotMultiplier { get; init; }
    public required double BeyondUniverseThreshold { get; init; }
    public required double BeyondUniverseReset { get; init; }

    /// <summary>Граница игровых суток — календарный день в этой таймзоне (кулдаун замера).</summary>
    public required string DayBoundaryTimeZone { get; init; }

    public required ModesConfig Modes { get; init; }

    public ModeConfig For(MeasurementMode mode) => mode switch
    {
        MeasurementMode.Calm => Modes.Calm,
        MeasurementMode.Risky => Modes.Risky,
        MeasurementMode.AllIn => Modes.AllIn,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    /// <summary>Файлы ресурсов можно комментировать и оставлять висячие запятые.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static GameConfig Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "Resources", "gameconfig.json");
        using var stream = File.OpenRead(path);
        var config = JsonSerializer.Deserialize<GameConfig>(stream, JsonOptions)
                     ?? throw new InvalidDataException($"Пустой конфиг: {path}");
        config.Validate();
        return config;
    }

    /// <summary>Битый конфиг — падаем на старте, а не молчим в проде.</summary>
    public void Validate()
    {
        Check(GrowthRollMin > 0 && GrowthRollMin < GrowthRollMax, "growthRoll: нужен 0 < min < max");
        Check(HazardBase > 0 && HazardBase < 1, "hazardBase вне (0,1)");
        Check(HazardScale > 0, "hazardScale ≤ 0");
        Check(HazardBase + HazardScale <= 1, "hazardBase + hazardScale > 1");
        Check(HazardSteepness > 0, "hazardSteepness ≤ 0");
        Check(HazardCap > 0 && HazardCap <= 1, "hazardCap вне (0,1]");
        Check(DropBaseMin > 0 && DropBaseMin < DropBaseMax, "dropBase: нужен 0 < min < max");
        Check(DropTaxMin >= 0 && DropTaxMin < DropTaxMax, "dropTax: нужен 0 ≤ min < max");
        Check(FallHeavyThreshold > 0 && FallHeavyThreshold < FallCatastrophicThreshold,
            "пороги тяжести отвала перепутаны");
        Check(JackpotMultiplier > 1, "jackpotMultiplier ≤ 1");
        Check(BeyondUniverseReset < BeyondUniverseThreshold, "гистерезис «за пределами» перепутан");
        Check(!string.IsNullOrWhiteSpace(DayBoundaryTimeZone), "dayBoundaryTimeZone пуст");
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(DayBoundaryTimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidDataException($"gameconfig: неизвестная таймзона «{DayBoundaryTimeZone}»", e);
        }
        foreach (var (m, name) in new[] { (Modes.Calm, "calm"), (Modes.Risky, "risky"), (Modes.AllIn, "allIn") })
        {
            Check(m.GrowthMult > 0, $"modes.{name}.growthMult ≤ 0");
            Check(m.RiskMult > 0, $"modes.{name}.riskMult ≤ 0");
            Check(m.JackpotChance is >= 0 and < 1, $"modes.{name}.jackpotChance вне [0,1)");
        }

        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException($"gameconfig: {message}");
        }
    }
}
