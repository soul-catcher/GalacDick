using System.Globalization;
using Galacdick.Domain;

namespace Galacdick.Messaging;

/// <summary>
/// Выбор объекта-сравнения (phrases-algorithm.md §6): кандидаты с отношением длины 1–30
/// (предпочтение 1.5–12), взвешенная случайность, анти-повтор через кольцо участника.
/// </summary>
public sealed class ComparisonPicker(IReadOnlyList<ComparisonEntry> entries)
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>«3 футбольных поля» для длины 10^logLength метров, либо null (щель шкалы).</summary>
    public string? Pick(double logLength, Member member, Random rng)
    {
        var meters = Math.Pow(10, logLength);
        var candidates = entries
            .Select(c => (Entry: c, Ratio: meters / c.Meters))
            .Where(c => c.Ratio is >= 1.0 and <= 30.0)
            .ToList();
        if (candidates.Count == 0) return null;

        var fresh = candidates.Where(c => !member.RecentComparisonIds.Contains(c.Entry.Id)).ToList();
        if (fresh.Count > 0) candidates = fresh; // кольцо исчерпало пул — ограничение снимается

        var picked = WeightedPick(candidates, rng);
        member.RememberComparison(picked.Entry.Id);
        return Render(picked.Entry, picked.Ratio);
    }

    private static (ComparisonEntry Entry, double Ratio) WeightedPick(
        List<(ComparisonEntry Entry, double Ratio)> candidates, Random rng)
    {
        double Weight((ComparisonEntry Entry, double Ratio) c) =>
            SizeBuckets.RarityWeight(c.Entry.Rarity) * (c.Ratio is >= 1.5 and <= 12.0 ? 3.0 : 1.0);

        var roll = rng.NextDouble() * candidates.Sum(Weight);
        foreach (var c in candidates)
        {
            roll -= Weight(c);
            if (roll <= 0) return c;
        }
        return candidates[^1];
    }

    private static string Render(ComparisonEntry entry, double ratio)
    {
        // «как 3 футбольных поля» смешнее «как 3.07»: с трёх штук округляем до целых
        var count = ratio >= 3.0 ? Math.Round(ratio) : Math.Round(ratio, 1);
        var countText = count.ToString(count == Math.Floor(count) ? "0" : "0.#", Ru);
        return $"{countText} {RussianPlurals.Select(count, entry.Plural)}";
    }
}
