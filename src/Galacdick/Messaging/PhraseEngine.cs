using System.Text.RegularExpressions;
using Galacdick.Domain;

namespace Galacdick.Messaging;

/// <summary>Замер — строка результата и одна целая шутка (phrases-algorithm.md §1).</summary>
public sealed partial class PhraseEngine(PhraseCatalog catalog, Random rng)
{
    private readonly ComparisonPicker _comparisons = new(catalog.Comparisons);

    public string ComposeMeasurement(Member member, MeasurementOutcome outcome) => outcome switch
    {
        MeasurementOutcome.Grown g => ComposeGrowth(member, g),
        MeasurementOutcome.Fallen f => ComposeFall(member, f),
        MeasurementOutcome.Cut c => ComposeCut(member, c),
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

    public string CutPrompt(string name, double oldLogLength, string startLength) =>
        Fill(catalog.Misc["cutPrompt"], new()
        {
            ["name"] = name, ["oldLength"] = catalog.Formatter.Format(oldLogLength),
            ["length"] = startLength,
        });

    public string CutCancelled(string name) =>
        $"✂️ {name} · отменено\n{CutLine(EventKind.CutCancelled, name)}";

    public string CutAtMinimum(string name, string startLength) =>
        $"✂️ {name} · уже {startLength} · сначала /grow\n{CutLine(EventKind.CutAtMinimum, name)}";

    public string NotYourCut(string name) => CutLine(EventKind.NotYourCut, name);

    private string CutLine(EventKind kind, string name) =>
        Fill(Pick(catalog.Events[kind]).Text, new() { ["name"] = name });

    public string Help() => catalog.Misc["help"];

    // ---------- Замеры ----------

    private string ComposeGrowth(Member member, MeasurementOutcome.Grown grown)
    {
        var result = grown.Result;
        var x = result.NewLogLength;
        var length = catalog.Formatter.Format(x);
        var delta = catalog.Formatter.FormatMeters(Math.Pow(10, x) - Math.Pow(10, result.OldLogLength));
        var score = $"{member.DisplayName} · +{delta} → {length}{Comparison(x, member)}";
        if (result.Jackpot) score += " · 🎰 Джекпот";
        if (grown.BeyondUniverse) score += " · 🌌 За пределами Вселенной";

        // Оба достижения видны в счёте, но последнее слово остаётся за одной шуткой.
        var pool = grown.BeyondUniverse ? catalog.Events[EventKind.Beyond]
            : result.Jackpot ? catalog.Events[EventKind.Jackpot]
            : FilterByX(catalog.Growth[SizeBuckets.Of(x)], x);
        var joke = Fill(PickAndRemember(pool, member).Text, new()
        {
            ["name"] = member.DisplayName, ["delta"] = delta, ["length"] = length,
        });
        return $"{score}\n{joke}";
    }

    private string ComposeCut(Member member, MeasurementOutcome.Cut cut)
    {
        var before = catalog.Formatter.Format(cut.OldLogLength);
        var after = catalog.Formatter.Format(cut.NewLogLength);
        var pool = catalog.Cuts[SizeBuckets.Of(cut.OldLogLength)];
        var joke = Fill(PickAndRemember(pool, member).Text, Name(member));
        return $"✂️ {member.DisplayName} · {before} → {after}\n{joke}";
    }

    private string ComposeFall(Member member, MeasurementOutcome.Fallen fallen)
    {
        var fall = fallen.Result;
        var oldX = fall.OldLogLength;
        var length = catalog.Formatter.Format(fall.NewLogLength);
        var lostMeters = Math.Pow(10, oldX) - Math.Pow(10, fall.NewLogLength);
        var lost = catalog.Formatter.FormatMeters(lostMeters);
        // Самый первый замер уже может дать обнуление на стартовой длине.
        var loss = lostMeters > 0 ? $"−{lost}{Comparison(Math.Log10(lostMeters), member)} · " : "";
        var label = fall.Zeroed ? "Обнуление" : "Отвал";
        var score = $"💥 {label} · {member.DisplayName} · {loss}осталось {length}";

        var pool = fall.Zeroed ? catalog.ZeroedFalls : catalog.Falls[(SizeBuckets.Of(oldX), fall.Severity)];
        var joke = Fill(PickAndRemember(FilterByX(pool, oldX), member).Text, new()
        {
            ["name"] = member.DisplayName, ["lost"] = lost, ["length"] = length,
            ["lostPercent"] = LengthFormatter.FormatLostPercent(oldX, fall.NewLogLength),
            ["oldLength"] = catalog.Formatter.Format(oldX),
        });
        return $"{score}\n{joke}";
    }

    private string Comparison(double x, Member member) =>
        _comparisons.Pick(x, member, rng) is { } text ? $" (≈ {text})" : "";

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
        // Когда игрок видел весь пул, выбираем из тех фраз, которые он видел давнее всего.
        if (fresh.Count == 0)
            fresh = pool.OrderBy(p => member.RecentPhraseIds.IndexOf(p.Id))
                .Take((pool.Count + 1) / 2).ToList();
        var picked = Pick(fresh);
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
