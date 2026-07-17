using Galacdick.Domain;
using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>
/// Сборка сообщений PhraseEngine на боевом каталоге (phrases-algorithm.md §1, §4):
/// заполнение всех плейсхолдеров, кольцо анти-повтора, масштабные хвосты, события.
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
        // {length} обязателен в каждой фразе роста → отформатированная длина всегда в тексте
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
        // Сид подобран под текущие пулы: окно из 20 сообщений без повтора основной фразы.
        // Токены постоянны (x не меняется), поэтому повтор шаблона = повтор первой строки
        var engine = new PhraseEngine(Catalog, new Random(9));

        var firstLines = new List<string>();
        for (var i = 0; i < 100; i++)
            firstLines.Add(engine.ComposeMeasurement(member, Grown(0.2, 0.3)).Split('\n')[0]);

        const int window = 20; // меньше кольца в 25 (phrases-algorithm.md §4)
        for (var start = 0; start + window <= firstLines.Count; start++)
            Assert.True(firstLines.Skip(start).Take(window).Distinct().Count() == window,
                $"повтор основной фразы в окне сообщений [{start}..{start + window - 1}]");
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

    // ---------- Хвосты-приправы ----------

    [Fact]
    public void AppendTail_NeverGluesForeignScaleTail()
    {
        var member = NewMember();
        var engine = new PhraseEngine(Catalog, new Random(7));

        // 200 сообщений на человеческом масштабе (~1 м): при ~35 % хвостов их наберётся десятки,
        // но бакетные хвосты чужих масштабов (город/планета/omega) не имеют права приклеиться
        for (var i = 0; i < 200; i++)
        {
            var message = engine.ComposeMeasurement(member, Grown(-0.1, 0.0));
            Assert.DoesNotContain("Пробка на объездной — это из-за тебя.", message);   // t-047, city
            Assert.DoesNotContain("Экватор нервно сверяет цифры.", message);           // t-049, planet
            Assert.DoesNotContain("Мультивселенная запросила инструкцию.", message);   // t-059, omega
        }
    }
}
