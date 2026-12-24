using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Galacdick.Domain;

namespace Galacdick.Messaging;

/// <summary>
/// Однократная загрузка и валидация всех JSON-пулов (phrases-algorithm.md §3, §7).
/// Битый ресурс — падение на старте с понятной ошибкой, а не молчание в проде.
/// </summary>
public sealed partial class PhraseCatalog
{
    public required IReadOnlyDictionary<SizeBucket, List<PhraseEntry>> Growth { get; init; }
    public required IReadOnlyDictionary<(SizeBucket, FallSeverity), List<PhraseEntry>> Falls { get; init; }
    public required IReadOnlyList<PhraseEntry> ZeroedFalls { get; init; }
    public required IReadOnlyDictionary<SizeBucket, List<PhraseEntry>> Cuts { get; init; }
    public required IReadOnlyList<PhraseEntry> Cooldown { get; init; }
    public required IReadOnlyDictionary<EventKind, List<PhraseEntry>> Events { get; init; }
    public required IReadOnlyDictionary<string, string> Misc { get; init; }
    public required IReadOnlyList<ComparisonEntry> Comparisons { get; init; }
    public required LengthFormatter Formatter { get; init; }

    private static readonly JsonSerializerOptions JsonOptions = new(GameConfig.JsonOptions)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static PhraseCatalog Load(string? resourcesDir = null)
    {
        var dir = resourcesDir ?? Path.Combine(AppContext.BaseDirectory, "Resources");

        var growth = ReadPhrases(Path.Combine(dir, "phrases", "growth.json"));
        var falls = ReadPhrases(Path.Combine(dir, "phrases", "falls.json"));
        var cuts = ReadPhrases(Path.Combine(dir, "phrases", "cuts.json"));
        var cooldown = ReadPhrases(Path.Combine(dir, "phrases", "cooldown.json"));
        var events = ReadPhrases(Path.Combine(dir, "phrases", "events.json"));
        var misc = ReadPhrases(Path.Combine(dir, "phrases", "misc.json"));
        var comparisons = Read<ComparisonsFile>(Path.Combine(dir, "comparisons.json")).Comparisons;
        var units = Read<UnitsFile>(Path.Combine(dir, "units.json")).Units;

        var catalog = new PhraseCatalog
        {
            Growth = growth.Where(p => p.Severity is null)
                .GroupBy(p => Require(p.Bucket, p.Id, "growth: у фразы нет bucket"))
                .ToDictionary(g => g.Key, g => g.ToList()),
            Falls = falls.Where(p => p.Severity is not null and not FallSeverity.Zeroed)
                .GroupBy(p => (Require(p.Bucket, p.Id, "falls: у фразы нет bucket"), p.Severity!.Value))
                .ToDictionary(g => g.Key, g => g.ToList()),
            ZeroedFalls = [.. falls.Where(p => p.Severity == FallSeverity.Zeroed)],
            Cuts = cuts.GroupBy(p => Require(p.Bucket, p.Id, "cuts: у фразы нет bucket"))
                .ToDictionary(g => g.Key, g => g.ToList()),
            Cooldown = cooldown,
            Events = events
                .GroupBy(p => Require(p.Event, p.Id, "events: у фразы нет event"))
                .ToDictionary(g => g.Key, g => g.ToList()),
            Misc = misc.ToDictionary(p => p.Id, p => p.Text),
            Comparisons = comparisons,
            Formatter = new LengthFormatter(units),
        };
        catalog.Validate(growth, falls, cuts, cooldown, events, comparisons, units);
        return catalog;
    }

    // ---------- Валидация ----------

    private static readonly string[] GrowthTokens = ["name", "delta", "length"];
    private static readonly string[] FallTokens = ["name", "lost", "lostPercent", "length", "oldLength"];
    private static readonly Dictionary<EventKind, string[]> EventTokens = new()
    {
        [EventKind.Jackpot] = ["name", "delta", "length"],
        [EventKind.Beyond] = ["name", "length"],
        [EventKind.KingOverthrow] = ["oldKing", "newKing", "length"],
        [EventKind.LeaderFall] = ["name", "lost", "lostPercent", "length"],
        [EventKind.NotYourButton] = ["name"],
        [EventKind.CutCancelled] = ["name"],
        [EventKind.CutAtMinimum] = ["name"],
        [EventKind.NotYourCut] = ["name"],
    };

    [GeneratedRegex(@"\{([a-zA-Z]+)\}")]
    private static partial Regex PlaceholderRegex();

    public static IEnumerable<string> PlaceholdersOf(string text) =>
        PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value);

    private void Validate(List<PhraseEntry> growth, List<PhraseEntry> falls, List<PhraseEntry> cuts,
        List<PhraseEntry> cooldown, List<PhraseEntry> events, List<ComparisonEntry> comparisons, List<UnitEntry> units)
    {
        var allIds = growth.Concat(falls).Concat(cuts).Concat(cooldown).Concat(events)
            .Select(p => p.Id).Concat(comparisons.Select(c => c.Id)).ToList();
        var duplicate = allIds.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1);
        Check(duplicate is null, $"дубль id «{duplicate?.Key}»");

        foreach (var p in growth)
            CheckTokens(p, GrowthTokens);
        foreach (var p in falls)
            CheckTokens(p, FallTokens);
        foreach (var p in cuts.Concat(cooldown))
            CheckTokens(p, ["name"]);
        foreach (var p in events)
            CheckTokens(p, EventTokens[Require(p.Event, p.Id, "events: нет event")]);

        foreach (var bucket in Enum.GetValues<SizeBucket>())
        {
            Check(Growth.TryGetValue(bucket, out var pool) && pool.Count > 0, $"growth: пуст бакет {bucket}");
            Check(Cuts.TryGetValue(bucket, out var cp) && cp.Count > 0, $"cuts: пуст бакет {bucket}");
            foreach (var severity in (FallSeverity[])[FallSeverity.Light, FallSeverity.Heavy, FallSeverity.Catastrophic])
                Check(Falls.TryGetValue((bucket, severity), out var fp) && fp.Count > 0,
                    $"falls: пуст пул {bucket}/{severity}");
        }
        Check(ZeroedFalls.Count > 0, "falls: пуст пул обнуления (severity=zeroed)");
        Check(Cooldown.Count > 0, "cooldown: пул пуст");
        foreach (var kind in Enum.GetValues<EventKind>())
            Check(Events.TryGetValue(kind, out var ep) && ep.Count > 0, $"events: пуст пул {kind}");
        foreach (var key in new[] { "help", "cutPrompt", "cutFirst", "cutExpired", "cutChanged" })
            Check(Misc.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text), $"misc: нет текста {key}");
        Check(PlaceholdersOf(Misc["cutPrompt"]).ToHashSet().SetEquals(["name", "oldLength", "length"]),
            "misc: подтверждение cutPrompt должно показывать имя, исходную и стартовую длину");
        Check(comparisons.Count > 0, "comparisons: каталог пуст");
        Check(units.Count >= 2 && units.Min(u => u.Meters) <= 0.01 && units.Max(u => u.Meters) >= 1e33,
            "units: лестница должна тянуться от сантиметров до запредельных единиц (≥ 1e33 м)");
        Check(units.DistinctBy(u => u.Meters).Count() == units.Count, "units: дубли размеров");
    }

    private static void CheckTokens(PhraseEntry p, string[] allowed)
    {
        var unknown = PlaceholdersOf(p.Text).FirstOrDefault(t => !allowed.Contains(t));
        Check(unknown is null, $"фраза «{p.Id}»: неизвестный плейсхолдер {{{unknown}}}");
        Check(!string.IsNullOrWhiteSpace(p.Text), $"фраза «{p.Id}»: пустой текст");
    }

    private static T Require<T>(T? value, string id, string message) where T : struct =>
        value ?? throw new InvalidDataException($"{message} (id «{id}»)");

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException($"ресурсы фраз: {message}");
    }

    private static List<PhraseEntry> ReadPhrases(string path) => Read<PhrasesFile>(path).Phrases;

    private static T Read<T>(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, JsonOptions)
               ?? throw new InvalidDataException($"пустой файл ресурсов: {path}");
    }

    private sealed record PhrasesFile(List<PhraseEntry> Phrases);
    private sealed record ComparisonsFile(List<ComparisonEntry> Comparisons);
    private sealed record UnitsFile(List<UnitEntry> Units);

    public string Stats =>
        $"рост {Growth.Sum(g => g.Value.Count)}, отвалы {Falls.Sum(f => f.Value.Count)} (+{ZeroedFalls.Count} обнуление), " +
        $"срезы {Cuts.Sum(g => g.Value.Count)}, кулдаун {Cooldown.Count}, события {Events.Sum(e => e.Value.Count)}, " +
        $"сравнения {Comparisons.Count}";
}
