using Galacdick.Domain;
using Galacdick.Messaging;
using Galacdick.Telegram;

namespace Galacdick.Tests;

/// <summary>Детект событий чата (диздок §5): сравнение короля до/после замера.</summary>
public class ChatEventDetectorTests
{
    private static readonly KingSnapshot Vasya = new(1, "Вася", 27.0);
    private static readonly KingSnapshot Petya = new(2, "Петя", 26.5);

    private static MeasurementOutcome.Fallen Fall(double oldX, double newX) =>
        new(new MeasurementResult.Fall(oldX, newX, oldX - newX, FallSeverity.Heavy));

    private static MeasurementOutcome.Grown Grow(double oldX, double newX) =>
        new(new MeasurementResult.Growth(oldX, newX, false), false, false);

    [Fact]
    public void KingFallsAndLosesThrone_BothEventsAnnounced()
    {
        var events = ChatEventDetector.Detect(Vasya, Petya, actorId: 1, Fall(27.0, 22.0));

        Assert.Equal(2, events.Count);
        var fell = Assert.IsType<ChatEvent.LeaderFell>(events[0]);
        Assert.Equal("Вася", fell.Name);
        Assert.Equal(27.0, fell.OldLogLength);
        Assert.Equal(22.0, fell.NewLogLength);
        var overthrow = Assert.IsType<ChatEvent.KingOverthrown>(events[1]);
        Assert.Equal(("Вася", "Петя", 26.5), (overthrow.OldKing, overthrow.NewKing, overthrow.NewKingLogLength));
    }

    [Fact]
    public void KingFallsButKeepsThrone_OnlyLeaderFall()
    {
        var stillVasya = Vasya with { LogLength = 25.0 };
        var events = ChatEventDetector.Detect(Vasya, stillVasya, actorId: 1, Fall(27.0, 25.0));

        var fell = Assert.IsType<ChatEvent.LeaderFell>(Assert.Single(events));
        Assert.Equal("Вася", fell.Name);
    }

    [Fact]
    public void NonKingFalls_NoEvents()
    {
        var events = ChatEventDetector.Detect(Vasya, Vasya, actorId: 2, Fall(26.5, 20.0));
        Assert.Empty(events);
    }

    [Fact]
    public void ChallengerOvertakesKing_OverthrowAnnounced()
    {
        var newKing = new KingSnapshot(2, "Петя", 27.2);
        var events = ChatEventDetector.Detect(Vasya, newKing, actorId: 2, Grow(26.5, 27.2));

        var overthrow = Assert.IsType<ChatEvent.KingOverthrown>(Assert.Single(events));
        Assert.Equal(("Вася", "Петя"), (overthrow.OldKing, overthrow.NewKing));
    }

    [Fact]
    public void FirstMemberOfChat_NoEventsEvenThoughKingAppeared()
    {
        var events = ChatEventDetector.Detect(null, Vasya, actorId: 1, Grow(-1.0, -0.92));
        Assert.Empty(events);
    }

    [Fact]
    public void KingGrowsAndStaysKing_NoEvents()
    {
        var events = ChatEventDetector.Detect(Vasya, Vasya with { LogLength = 27.1 }, actorId: 1, Grow(27.0, 27.1));
        Assert.Empty(events);
    }

    [Fact]
    public void CooldownOutcome_NoEvents()
    {
        var events = ChatEventDetector.Detect(Vasya, Vasya, actorId: 1,
            new MeasurementOutcome.Cooldown(new DateOnly(2026, 7, 18)));
        Assert.Empty(events);
    }
}
