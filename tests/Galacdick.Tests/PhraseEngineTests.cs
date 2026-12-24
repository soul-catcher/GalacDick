using Galacdick.Domain;
using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>
/// Сборка сообщений PhraseEngine на боевом каталоге (phrases-algorithm.md §1, §4):
/// заполнение всех плейсхолдеров, кольцо анти-повтора, выбор одной шутки, события.
/// Где важен конкретный выбор фразы — FakeRandom (бросок 0.0 берёт первую фразу пула);
/// где важна только структура сообщения — Random с фиксированным сидом.
/// </summary>
public class PhraseEngineTests
{
    private static readonly GameConfig Config = GameConfig.Load();
    private static readonly PhraseCatalog Catalog = PhraseCatalog.Load();
    private static readonly DateTime NowUtc = new(2026, 7, 17, 12, 0, 0, DateTimeKind.Utc);

    private static Member NewMember() => Member.Create(-1001, 42, "Космонавт", Config, NowUtc);

    private static MeasurementOutcome.Grown Grown(double oldX, double newX) =>
        new(new MeasurementResult.Growth(oldX, newX, Jackpot: false), BeyondUniverse: false, NewRecord: false);

    private static void AssertClean(string message)
    {
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain('{', message); // все плейсхолдеры заполнены
        Assert.DoesNotContain('}', message);
    }

    // ---------- Рост ----------

    [Fact]
    public void ComposeMeasurement_Grown_ContainsFormattedLengthWithoutPlaceholders()
    {
        var engine = new PhraseEngine(Catalog, new Random(42));

        var message = engine.ComposeMeasurement(NewMember(), Grown(-1.0, 0.0));

        AssertClean(message);
        Assert.Contains(Catalog.Formatter.Format(0.0), message); // «1 м»
    }

    [Fact]
    public void ComposeMeasurement_Grown_FillsAntiRepeatRings()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(42));

        engine.ComposeMeasurement(member, Grown(-1.0, 0.0));

        Assert.NotEmpty(member.RecentPhraseIds);     // фраза исхода запомнена
        Assert.NotEmpty(member.RecentComparisonIds); // на 1 м кандидат-сравнение обязан найтись
    }

    [Fact]
    public void ComposeMeasurement_HundredGrowthsAcrossAllBuckets_NoPlaceholderLeaks()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(20260718));

        // 100 шагов по 0.31 порядка: от 10 см до мультивселенной, через все 8 бакетов
        var x = -1.0;
        for (var i = 0; i < 100; i++)
        {
            var newX = x + 0.31;
            AssertClean(engine.ComposeMeasurement(member, Grown(x, newX)));
            x = newX;
        }
    }

    [Fact]
    public void ComposeMeasurement_MainPhraseDoesNotRepeatWithinRingWindow()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(9));
        var jokes = new HashSet<string>();
        for (var i = 0; i < 20; i++)
        {
            var message = engine.ComposeMeasurement(member, Grown(0.2, 0.3));
            Assert.True(jokes.Add(message.Split('\n', 2)[1]), $"повтор шутки: {message}");
        }
    }

    // ---------- Отвал ----------

    [Fact]
    public void ComposeMeasurement_Fallen_NoPlaceholderLeaks()
    {
        var engine = new PhraseEngine(Catalog, new Random(5));
        var fallen = new MeasurementOutcome.Fallen(
            new MeasurementResult.Fall(10.0, 7.0, Drop: 3.0, FallSeverity.Heavy));

        AssertClean(engine.ComposeMeasurement(NewMember(), fallen));
    }

    [Fact]
    public void ComposeMeasurement_ZeroedFall_NoPlaceholderLeaks()
    {
        var engine = new PhraseEngine(Catalog, new Random(5));
        var fallen = new MeasurementOutcome.Fallen(
            new MeasurementResult.Fall(1.5, -1.0, Drop: 2.6, FallSeverity.Zeroed));

        AssertClean(engine.ComposeMeasurement(NewMember(), fallen));
    }

    [Fact]
    public void FirstRollZeroed_DoesNotReportNegativeZeroOrCompareANonexistentLoss()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new FakeRandom(0));
        var fall = new MeasurementOutcome.Fallen(new MeasurementResult.Fall(-1, -1, 2.5, FallSeverity.Zeroed));

        var parts = engine.ComposeMeasurement(member, fall).Split('\n', 2);
        Assert.Equal("💥 Обнуление · Космонавт · осталось 10 см", parts[0]);
        AssertClean(parts[1]);
        Assert.Empty(member.RecentComparisonIds);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Zeroed_RespectsTheSizeBeforeTheRoll(double oldX)
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(42));
        var fall = new MeasurementOutcome.Fallen(new MeasurementResult.Fall(oldX, -1, 2.5, FallSeverity.Zeroed));
        var expected = Catalog.ZeroedFalls
            .Where(p => (p.MinX ?? double.MinValue) <= oldX && oldX <= (p.MaxX ?? double.MaxValue))
            .Select(p => p.Id).ToHashSet();

        for (var i = 0; i < expected.Count; i++)
            engine.ComposeMeasurement(member, fall);

        Assert.Equal(expected.Order(), member.RecentPhraseIds.Order());
    }

    // ---------- Кулдаун ----------

    [Fact]
    public void ComposeMeasurement_Cooldown_GivesCleanPhraseAndRemembersIt()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new FakeRandom(0.0)); // ровно один бросок выбора

        var message = engine.ComposeMeasurement(
            member, new MeasurementOutcome.Cooldown(new DateOnly(2026, 7, 17)));

        AssertClean(message);
        Assert.NotEmpty(member.RecentPhraseIds); // кулдаун-фразы крутятся через то же кольцо
    }

    [Fact]
    public void Cooldown_ExhaustedPoolDoesNotRepeatTheLastJoke()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new FakeRandom(0));
        foreach (var phrase in Catalog.Cooldown.Reverse()) member.RememberPhrase(phrase.Id);
        var previous = member.RecentPhraseIds[^1];

        engine.ComposeMeasurement(member, new MeasurementOutcome.Cooldown(new DateOnly(2026, 7, 17)));

        Assert.NotEqual(previous, member.RecentPhraseIds[^1]);
    }

    // ---------- События чата ----------

    [Fact]
    public void ComposeEvent_KingOverthrown_ContainsBothNames()
    {
        var engine = new PhraseEngine(Catalog, new FakeRandom(0.0));

        var message = engine.ComposeEvent(new ChatEvent.KingOverthrown("Вася", "Петя", 27.0));

        AssertClean(message);
        Assert.Contains("Вася", message);
        Assert.Contains("Петя", message);
    }

    [Fact]
    public void ComposeEvent_LeaderFell_ContainsNameAndLostPercent()
    {
        var engine = new PhraseEngine(Catalog, new FakeRandom(0.0));

        // 10^(24.477121254719663 − 28) = 3.0e−4 остатка → потеряно 99.97 %
        var message = engine.ComposeEvent(new ChatEvent.LeaderFell("Вася", 28.0, 24.477121254719663));

        AssertClean(message);
        Assert.Contains("Вася", message);
        Assert.Contains("99,97 %", message);
    }

    [Fact]
    public void NotYourButton_And_Help_AreNotEmpty()
    {
        var engine = new PhraseEngine(Catalog, new FakeRandom(0.0));

        AssertClean(engine.NotYourButton("Вася"));
        Assert.False(string.IsNullOrWhiteSpace(engine.Help()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Growth_ReportsAllBonusesButTellsOneJoke(bool jackpot, bool beyond)
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(4));
        var x = beyond ? 28.1 : 0.0;
        var outcome = new MeasurementOutcome.Grown(
            new MeasurementResult.Growth(x - 0.2, x, jackpot), beyond, NewRecord: true);

        var parts = engine.ComposeMeasurement(member, outcome).Split('\n', 2);
        Assert.Equal(2, parts.Length);
        Assert.Equal(jackpot, parts[0].Contains("Джекпот"));
        Assert.Equal(beyond, parts[0].Contains("За пределами"));
        Assert.Contains(Catalog.Formatter.Format(x), parts[0]);
        var delta = Catalog.Formatter.FormatMeters(Math.Pow(10, x) - Math.Pow(10, x - 0.2));
        Assert.Contains("+" + delta, parts[0]);

        var pool = beyond ? Catalog.Events[EventKind.Beyond]
            : jackpot ? Catalog.Events[EventKind.Jackpot] : Catalog.Growth[SizeBucket.Human];
        var id = Assert.Single(member.RecentPhraseIds);
        var selected = Assert.Single(pool, p => p.Id == id);
        var expected = selected.Text.Replace("{name}", member.DisplayName)
            .Replace("{length}", Catalog.Formatter.Format(x)).Replace("{delta}", delta);
        Assert.Equal(expected, parts[1]);
    }

    [Fact]
    public void Fall_DescribesTheLostPieceAtItsOriginalScale()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(6));
        var fall = new MeasurementOutcome.Fallen(new MeasurementResult.Fall(3, 0, 3, FallSeverity.Heavy));

        var parts = engine.ComposeMeasurement(member, fall).Split('\n', 2);
        Assert.Contains("−999 м", parts[0]);
        Assert.Contains("осталось 1 м", parts[0]);
        var id = Assert.Single(member.RecentPhraseIds);
        var selected = Assert.Single(Catalog.Falls[(SizeBucket.City, FallSeverity.Heavy)], p => p.Id == id);
        Assert.Equal(selected.Text.Replace("{name}", member.DisplayName), parts[1]);
    }

    [Fact]
    public void Growth_WithoutComparison_StillPrintsTheScoreAndJoke()
    {
        var engine = new PhraseEngine(Catalog, new Random(1));
        var parts = engine.ComposeMeasurement(NewMember(), Grown(49.9, 50)).Split('\n', 2);
        Assert.Contains(Catalog.Formatter.Format(50), parts[0]);
        Assert.DoesNotContain("≈", parts[0]);
        AssertClean(parts[1]);
    }
}
