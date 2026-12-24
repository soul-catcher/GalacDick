using Galacdick.Domain;
using Galacdick.Messaging;
using Galacdick.Telegram;

namespace Galacdick.Tests;

public class CutTests
{
    private static readonly GameConfig Config = GameConfig.Load();
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static Member Player() => Member.Create(1, 42, "Вася", Config, DateTime.UnixEpoch);

    private static void Grow(Member player, double dx) =>
        player.Measure(MeasurementMode.Calm, Config, new FakeRandom(Rolls.GrowthBy(Config, dx)), Today);

    [Fact]
    public void Cut_RequiresGrowthAndCannotBeReplayed()
    {
        var player = Player();
        Assert.Null(player.Cut(Config, 0));
        Assert.Null(player.LastMeasuredOn);
        Grow(player, 1);

        Assert.NotNull(player.Cut(Config, 1));
        Assert.Null(player.Cut(Config, 1));
        Assert.Equal(Config.StartLogLength, player.LogLength);
    }

    [Fact]
    public void Cut_LaterMeasurementInvalidatesConfirmation()
    {
        var player = Player();
        Grow(player, 1);
        var previous = player.TotalMeasurements;
        player.Measure(MeasurementMode.Calm, Config, new FakeRandom(Rolls.GrowthBy(Config, 2)), Today,
            enforceCooldown: false);
        var grown = player.LogLength;

        Assert.Null(player.Cut(Config, previous));
        Assert.Equal(grown, player.LogLength);
    }

    [Fact]
    public void Cut_KeepsRecordStatsAndCooldown_RearmsBeyond()
    {
        var player = Player();
        Grow(player, 30);
        Assert.False(player.BeyondUniverseArmed);
        var peak = player.LogLength;

        var cut = Assert.IsType<MeasurementOutcome.Cut>(player.Cut(Config, 1));

        Assert.Equal(peak, cut.OldLogLength);
        Assert.Equal(Config.StartLogLength, cut.NewLogLength);
        Assert.Equal(Config.StartLogLength, player.LogLength);
        Assert.Equal(peak, player.MaxLogLength);
        Assert.Equal(1, player.TotalMeasurements);
        Assert.Equal(0, player.TotalFalls);
        Assert.Equal(Today, player.LastMeasuredOn);
        Assert.True(player.BeyondUniverseArmed);
        Assert.IsType<MeasurementOutcome.Cooldown>(
            player.Measure(MeasurementMode.Calm, Config, new FakeRandom(), Today));

        var next = player.Measure(MeasurementMode.Calm, Config, new FakeRandom(Rolls.GrowthBy(Config, 30)),
            Today.AddDays(1));
        Assert.True(Assert.IsType<MeasurementOutcome.Grown>(next).BeyondUniverse);
    }

    [Fact]
    public void Cut_AnnouncesOnlyAnActualChangeOfLeader()
    {
        var before = new KingSnapshot(42, "Вася", 4);
        var cut = new MeasurementOutcome.Cut(4, Config.StartLogLength);
        var after = new KingSnapshot(7, "Петя", 3);
        var events = ChatEventDetector.Detect(before, after, 42, cut);
        Assert.IsType<ChatEvent.KingOverthrown>(Assert.Single(events));
        Assert.Empty(ChatEventDetector.Detect(before, before with { LogLength = cut.NewLogLength }, 42, cut));
    }

    [Theory]
    [InlineData(-0.9, SizeBucket.Human)]
    [InlineData(2, SizeBucket.City)]
    [InlineData(6, SizeBucket.Planet)]
    [InlineData(10, SizeBucket.Space)]
    [InlineData(16, SizeBucket.Stellar)]
    [InlineData(20, SizeBucket.Galactic)]
    [InlineData(26, SizeBucket.Universal)]
    [InlineData(29, SizeBucket.Omega)]
    public void Cut_TellsOneWholeJokeAtOriginalScaleWithoutRepeats(double x, SizeBucket bucket)
    {
        var catalog = PhraseCatalog.Load();
        var engine = new PhraseEngine(catalog, new Random(42));
        var player = Player();
        var outcome = new MeasurementOutcome.Cut(x, Config.StartLogLength);
        var pool = catalog.Cuts[bucket];
        var seen = new HashSet<string>();
        for (var i = 0; i < Math.Min(25, pool.Count); i++)
        {
            var result = engine.ComposeMeasurement(player, outcome).Split('\n', 2);
            Assert.Contains("Вася", result[0]);
            Assert.Contains(catalog.Formatter.Format(x), result[0]);
            Assert.Contains("→ 10 см", result[0]);
            var joke = Assert.Single(pool, p => p.Id == player.RecentPhraseIds[^1]);
            Assert.True(seen.Add(joke.Id));
            Assert.Equal(joke.Text.Replace("{name}", player.DisplayName), result[1]);
        }
    }

    [Fact]
    public void Cut_AppearsInHelpAndAllWrongButtonResponsesFitAToast()
    {
        var catalog = PhraseCatalog.Load();
        Assert.Contains("/cut", catalog.Misc["help"]);
        Assert.All(catalog.Events[EventKind.NotYourCut], p =>
            Assert.InRange(p.Text.Replace("{name}", new string('Я', 128)).Length, 1, 200));
    }
}
