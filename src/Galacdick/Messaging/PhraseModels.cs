using System.Text.Json.Serialization;
using Galacdick.Domain;

namespace Galacdick.Messaging;

/// <summary>Редкость фразы/сравнения: веса выборки в phrases-algorithm.md §4.</summary>
public enum Rarity { Common, Uncommon, Rare, Legendary }

/// <summary>Размерный бакет юмора — пороги из phrases-algorithm.md §2.</summary>
public enum SizeBucket { Human, City, Planet, Space, Stellar, Galactic, Universal, Omega }

public static class SizeBuckets
{
    public static SizeBucket Of(double x) => x switch
    {
        < 0.5 => SizeBucket.Human,
        < 4 => SizeBucket.City,
        < 8 => SizeBucket.Planet,
        < 13 => SizeBucket.Space,
        < 18 => SizeBucket.Stellar,
        < 23 => SizeBucket.Galactic,
        < 28 => SizeBucket.Universal,
        _ => SizeBucket.Omega,
    };

    public static double RarityWeight(Rarity r) => r switch
    {
        Rarity.Common => 10.0,
        Rarity.Uncommon => 4.0,
        Rarity.Rare => 1.0,
        _ => 0.15,
    };
}

/// <summary>Событийные пулы (events.json, ключ "event").</summary>
public enum EventKind
{
    Jackpot, Beyond, KingOverthrow, LeaderFall, NotYourButton,
    CutCancelled, CutAtMinimum, NotYourCut
}

/// <summary>
/// Формы склонения при числительных: one — «1 …», few — «2–4 …», many — «5+ …»,
/// fractional — дробное количество (родительный ед.: «1,5 Эйфелевой башни»); по умолчанию few.
/// </summary>
public sealed record PluralForms
{
    public required string One { get; init; }
    public required string Few { get; init; }
    public required string Many { get; init; }
    public string? Fractional { get; init; }
}

/// <summary>Одна заготовка фразы. Пул определяется файлом; поля-селекторы — бакет/тяжесть/событие.</summary>
public sealed record PhraseEntry
{
    public required string Id { get; init; }
    public required string Text { get; init; }
    public Rarity Rarity { get; init; } = Rarity.Common;
    public SizeBucket? Bucket { get; init; }
    public FallSeverity? Severity { get; init; }
    [JsonPropertyName("event")]
    public EventKind? Event { get; init; }
    /// <summary>Тонкая нарезка внутри бакета (например, фраза про МКС уместна не на всём planet).</summary>
    public double? MinX { get; init; }
    public double? MaxX { get; init; }
}

/// <summary>Объект-сравнение («…это как 3 футбольных поля»).</summary>
public sealed record ComparisonEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required double Meters { get; init; }
    public required string Category { get; init; }
    public string? Emoji { get; init; }
    public required PluralForms Plural { get; init; }
    public Rarity Rarity { get; init; } = Rarity.Common;
}

/// <summary>Ступень лестницы единиц длины (units.json): от см до выдуманных мега-единиц.</summary>
public sealed record UnitEntry
{
    public required string Id { get; init; }
    public required double Meters { get; init; }
    public required PluralForms Forms { get; init; }
}
