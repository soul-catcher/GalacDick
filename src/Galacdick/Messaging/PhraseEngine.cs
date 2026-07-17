using System.Text;
using System.Text.RegularExpressions;
using Galacdick.Domain;

namespace Galacdick.Messaging;

/// <summary>
/// Сборка сообщений из слотов (phrases-algorithm.md §1):
/// фраза исхода + [хвост-приправа] + [событийные строки]. Анти-повтор — кольца участника.
/// </summary>
public sealed partial class PhraseEngine(PhraseCatalog catalog, Random rng)
{
    /// <summary>Вероятность хвоста-приправы (phrases-algorithm.md §1).</summary>
    private const double TailChance = 0.35;

    public string ComposeMeasurement(Member member, MeasurementOutcome outcome) => outcome switch
    {
        MeasurementOutcome.Grown g => ComposeGrowth(member, g),
        MeasurementOutcome.Fallen f => ComposeFall(member, f),
        MeasurementOutcome.Cooldown => Fill(PickAndRemember(catalog.Cooldown, member).Text, Name(member)),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    public string ComposeEvent(ChatEvent evt) => evt switch
    {
        ChatEvent.KingOverthrown k => Fill(Pick(catalog.Events[EventKind.KingOverthrow]).Text, new()
        {
            ["oldKing"] = k.OldKing,
            ["newKing"] = k.NewKing,
            ["length"] = catalog.Formatter.Format(k.NewKingLogLength),
        }),
        ChatEvent.LeaderFell f => Fill(Pick(catalog.Events[EventKind.LeaderFall]).Text, new()
        {
            ["name"] = f.Name,
            ["lost"] = LostText(f.OldLogLength, f.NewLogLength),
            ["lostPercent"] = LengthFormatter.FormatLostPercent(f.OldLogLength, f.NewLogLength),
            ["length"] = catalog.Formatter.Format(f.NewLogLength),
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(evt)),
    };

    public string NotYourButton(string name) =>
        Fill(Pick(catalog.Events[EventKind.NotYourButton]).Text, new() { ["name"] = name });

    public string Help() => catalog.Misc["help"];

    // ---------- Рост ----------

    private string ComposeGrowth(Member member, MeasurementOutcome.Grown grown)
    {
        var newX = grown.Result.NewLogLength;
        var comparison = new ComparisonPicker(catalog.Comparisons).Pick(newX, member, rng);
        var tokens = new Dictionary<string, string>
        {
            ["name"] = member.DisplayName,
            ["delta"] = catalog.Formatter.FormatMeters(
                Math.Pow(10, newX) - Math.Pow(10, grown.Result.OldLogLength)),
            ["length"] = catalog.Formatter.Format(newX),
            ["comparison"] = comparison ?? "",
        };

        var pool = FilterByX(catalog.Growth[SizeBuckets.Of(newX)], newX);
        if (comparison is null)
            pool = [.. pool.Where(p => !PhraseCatalog.PlaceholdersOf(p.Text).Contains("comparison"))];

        var message = new StringBuilder();
        if (grown.Result.Jackpot)
            message.AppendLine(Fill(Pick(catalog.Events[EventKind.Jackpot]).Text, tokens));
        message.Append(Fill(PickAndRemember(pool, member).Text, tokens));
        AppendTail(message, member, SizeBuckets.Of(newX));
        if (grown.BeyondUniverse)
            message.Append('\n').Append(Fill(Pick(catalog.Events[EventKind.Beyond]).Text, tokens));
        return message.ToString();
    }

    // ---------- Отвал ----------

    private string ComposeFall(Member member, MeasurementOutcome.Fallen fallen)
    {
        var fall = fallen.Result;
        var oldX = fall.OldLogLength;
        // Отвал описывает то, ЧТО отвалилось: бакет по старому x, сравнение — для потерянной длины
        var comparison = new ComparisonPicker(catalog.Comparisons)
            .Pick(Math.Log10(Math.Pow(10, oldX) - Math.Pow(10, fall.NewLogLength)), member, rng);
        var tokens = new Dictionary<string, string>
        {
            ["name"] = member.DisplayName,
            ["lost"] = LostText(oldX, fall.NewLogLength),
            ["lostPercent"] = LengthFormatter.FormatLostPercent(oldX, fall.NewLogLength),
            ["length"] = catalog.Formatter.Format(fall.NewLogLength),
            ["oldLength"] = catalog.Formatter.Format(oldX),
            ["comparison"] = comparison ?? "",
        };

        var pool = fall.Severity == FallSeverity.Zeroed
            ? catalog.ZeroedFalls
            : FilterByX(catalog.Falls[(SizeBuckets.Of(oldX), fall.Severity)], oldX);
        if (comparison is null)
            pool = [.. pool.Where(p => !PhraseCatalog.PlaceholdersOf(p.Text).Contains("comparison"))];

        var message = new StringBuilder(Fill(PickAndRemember(pool, member).Text, tokens));
        AppendTail(message, member, SizeBuckets.Of(oldX));
        return message.ToString();
    }

    // ---------- Общее ----------

    private void AppendTail(StringBuilder message, Member member, SizeBucket bucket)
    {
        if (rng.NextDouble() >= TailChance) return;
        // Универсальные хвосты + хвосты текущего масштаба; чужой масштаб не приклеиваем
        var pool = catalog.Tails.Where(t => t.Bucket is null || t.Bucket == bucket).ToList();
        var tail = PickAndRemember(pool, member);
        message.Append('\n').Append(Fill(tail.Text, Name(member)));
    }

    private string LostText(double oldX, double newX) =>
        catalog.Formatter.FormatMeters(Math.Pow(10, oldX) - Math.Pow(10, newX));

    private static IReadOnlyList<PhraseEntry> FilterByX(IReadOnlyList<PhraseEntry> pool, double x)
    {
        var filtered = pool.Where(p => (p.MinX ?? double.MinValue) <= x && x <= (p.MaxX ?? double.MaxValue)).ToList();
        return filtered.Count > 0 ? filtered : pool; // нарезка не должна опустошать пул
    }

    private PhraseEntry PickAndRemember(IReadOnlyList<PhraseEntry> pool, Member member)
    {
        var fresh = pool.Where(p => !member.RecentPhraseIds.Contains(p.Id)).ToList();
        var picked = Pick(fresh.Count > 0 ? fresh : pool); // кольцо исчерпало пул — снимаем
        member.RememberPhrase(picked.Id);
        return picked;
    }

    private PhraseEntry Pick(IReadOnlyList<PhraseEntry> pool)
    {
        if (pool.Count == 0) throw new InvalidOperationException("пул фраз пуст — валидация каталога пропустила дыру");
        var roll = rng.NextDouble() * pool.Sum(p => SizeBuckets.RarityWeight(p.Rarity));
        foreach (var p in pool)
        {
            roll -= SizeBuckets.RarityWeight(p.Rarity);
            if (roll <= 0) return p;
        }
        return pool[^1];
    }

    private static Dictionary<string, string> Name(Member member) => new() { ["name"] = member.DisplayName };

    private static string Fill(string template, Dictionary<string, string> tokens)
    {
        // Одним проходом: подставленные значения повторно не сканируются —
        // юзер с именем «{length}» получит именно такое имя, а не чужой токен
        var filled = TokenRegex().Replace(template,
            m => tokens.TryGetValue(m.Groups[1].Value, out var value) ? value : m.Value);
        // «1 352 а.е.» + точка шаблона = «а.е..» — схлопываем, не трогая многоточия
        return DoubleDotRegex().Replace(filled, ".");
    }

    [GeneratedRegex(@"\{([a-zA-Z]+)\}")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"(?<!\.)\.\.(?!\.)")]
    private static partial Regex DoubleDotRegex();
}
