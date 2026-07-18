using Galacdick.Domain;

namespace Galacdick.Tests;

/// <summary>
/// Агрегат Member: создание, кулдаун (одна попытка в игровые сутки), мутации состояния
/// при росте/отвале и гистерезис события «улетел за пределы» (диздок §5).
/// Состояние готовится последовательностью настоящих замеров с FakeRandom — приватные
/// сеттеры не обходим.
/// </summary>
public class MemberTests
{
    /// <summary>Боевой конфиг — тот же Resources/gameconfig.json, что и у бота.</summary>
    private static readonly GameConfig Config = GameConfig.Load();

    private static readonly DateTime NowUtc = new(2026, 7, 17, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day1 = new(2026, 7, 17);

    private static Member NewMember() => Member.Create(-1001, 42, "Космонавт", Config, NowUtc);

    /// <summary>Замер с гарантированным ростом ровно до <paramref name="newX"/> (Calm, без джекпота).</summary>
    private static MeasurementOutcome.Grown GrowTo(Member m, DateOnly day, double newX)
    {
        var rng = new FakeRandom(Rolls.GrowthBy(Config, newX - m.LogLength));
        var outcome = Assert.IsType<MeasurementOutcome.Grown>(m.Measure(MeasurementMode.Calm, Config, rng, day));
        Assert.Equal(0, rng.Remaining); // ровно три броска
        Assert.Equal(newX, m.LogLength, 1e-9);
        return outcome;
    }

    /// <summary>Замер с гарантированным отвалом ровно до <paramref name="newX"/> (налог на высоту занулён).</summary>
    private static MeasurementOutcome.Fallen FallTo(Member m, DateOnly day, double newX)
    {
        var rng = new FakeRandom(Rolls.FallBy(Config, m.LogLength, m.LogLength - newX));
        var outcome = Assert.IsType<MeasurementOutcome.Fallen>(m.Measure(MeasurementMode.Calm, Config, rng, day));
        Assert.Equal(0, rng.Remaining);
        Assert.Equal(newX, m.LogLength, 1e-9);
        return outcome;
    }

    // ---------- Создание ----------

    [Fact]
    public void Create_StartsAtConfiguredLengthWithArmedHysteresis()
    {
        var m = Member.Create(-1001, 42, "Космонавт", Config, NowUtc);

        Assert.Equal(-1001, m.ChatId);
        Assert.Equal(42, m.UserId);
        Assert.Equal("Космонавт", m.DisplayName);
        Assert.Equal(Config.StartLogLength, m.LogLength);
        Assert.Equal(Config.StartLogLength, m.MaxLogLength); // рекорд = старт, не 0
        Assert.True(m.BeyondUniverseArmed); // событие «за пределы» взведено с рождения
        Assert.Null(m.LastMeasuredOn);
        Assert.Equal(0, m.TotalMeasurements);
        Assert.Equal(0, m.TotalFalls);
        Assert.Equal(NowUtc, m.CreatedAtUtc);
        Assert.Empty(m.RecentPhraseIds);
        Assert.Empty(m.RecentComparisonIds);
    }

    // ---------- Кулдаун ----------

    [Fact]
    public void Measure_SecondTimeSameDayIsCooldownAndMutatesNothing()
    {
        var m = NewMember();
        GrowTo(m, Day1, 0.0); // первый замер суток прошёл

        var before = (m.DisplayName, m.LogLength, m.MaxLogLength, m.TotalMeasurements,
            m.TotalFalls, m.LastMeasuredOn, m.BeyondUniverseArmed, m.CreatedAtUtc);
        var phraseRing = m.RecentPhraseIds.ToArray();
        var comparisonRing = m.RecentComparisonIds.ToArray();
        var rng = new FakeRandom(); // пустая очередь: кулдаун не имеет права трогать RNG

        var outcome = m.Measure(MeasurementMode.AllIn, Config, rng, Day1);

        var cooldown = Assert.IsType<MeasurementOutcome.Cooldown>(outcome);
        Assert.Equal(Day1, cooldown.AlreadyMeasuredOn);
        Assert.Equal(before, (m.DisplayName, m.LogLength, m.MaxLogLength, m.TotalMeasurements,
            m.TotalFalls, m.LastMeasuredOn, m.BeyondUniverseArmed, m.CreatedAtUtc));
        Assert.Equal(phraseRing, m.RecentPhraseIds);
        Assert.Equal(comparisonRing, m.RecentComparisonIds);
    }

    [Fact]
    public void Measure_WithoutCooldownRemeasuresSameDay()
    {
        // Личка с ботом: суточный лимит снят, механика замера та же (диздок §1)
        var m = NewMember();
        GrowTo(m, Day1, 0.0);

        var rng = new FakeRandom(Rolls.GrowthBy(Config, 1.0));
        var outcome = m.Measure(MeasurementMode.Calm, Config, rng, Day1, enforceCooldown: false);

        Assert.IsType<MeasurementOutcome.Grown>(outcome);
        Assert.Equal(1.0, m.LogLength, 1e-9);
        Assert.Equal(2, m.TotalMeasurements); // попытка тратится как обычно
        Assert.Equal(Day1, m.LastMeasuredOn);
    }

    [Fact]
    public void Measure_NextDayWorksAgain()
    {
        var m = NewMember();
        GrowTo(m, Day1, 0.0);

        GrowTo(m, Day1.AddDays(1), 1.0);

        Assert.Equal(2, m.TotalMeasurements);
        Assert.Equal(Day1.AddDays(1), m.LastMeasuredOn);
    }

    [Fact]
    public void Measure_LastMeasuredInFutureIsCooldown()
    {
        // Перевод часов назад: LastMeasuredOn «из будущего» — тоже кулдаун (сравнение «≥»)
        var m = NewMember();
        GrowTo(m, Day1.AddDays(5), 0.0);

        var outcome = m.Measure(MeasurementMode.Calm, Config, new FakeRandom(), Day1);

        var cooldown = Assert.IsType<MeasurementOutcome.Cooldown>(outcome);
        Assert.Equal(Day1.AddDays(5), cooldown.AlreadyMeasuredOn);
        Assert.Equal(Day1.AddDays(5), m.LastMeasuredOn); // день не перезаписан назад
    }

    // ---------- Рост ----------

    [Fact]
    public void Measure_GrowthUpdatesLengthCountersAndRecord()
    {
        var m = NewMember();

        var outcome = GrowTo(m, Day1, 5.0);

        Assert.True(outcome.NewRecord);
        Assert.Equal(5.0, m.MaxLogLength, 1e-9); // рекорд подтянут за длиной
        Assert.Equal(1, m.TotalMeasurements);
        Assert.Equal(0, m.TotalFalls);
        Assert.Equal(Day1, m.LastMeasuredOn);
        Assert.False(outcome.BeyondUniverse); // до порога далеко
    }

    [Fact]
    public void Measure_GrowthBelowOldRecordIsNotNewRecord()
    {
        var m = NewMember();
        GrowTo(m, Day1, 10.0);           // рекорд ≈ 10
        FallTo(m, Day1.AddDays(1), 5.0); // откат
        var record = m.MaxLogLength;

        var outcome = GrowTo(m, Day1.AddDays(2), 6.0); // вырос, но рекорд не перебил

        Assert.False(outcome.NewRecord);
        Assert.Equal(record, m.MaxLogLength); // рекорд не тронут
    }

    // ---------- Отвал ----------

    [Fact]
    public void Measure_FallCountsAttemptAndFallButKeepsRecord()
    {
        var m = NewMember();
        GrowTo(m, Day1, 10.0);
        var record = m.MaxLogLength;

        var outcome = FallTo(m, Day1.AddDays(1), 7.0);

        Assert.Equal(2, m.TotalMeasurements); // отвал — тоже потраченная попытка
        Assert.Equal(1, m.TotalFalls);
        Assert.Equal(record, m.MaxLogLength); // личный рекорд отвалом не сбивается
        Assert.Equal(7.0, outcome.Result.NewLogLength, 1e-9);
    }

    // ---------- Гистерезис «улетел за пределы» (диздок §5) ----------

    [Fact]
    public void BeyondUniverse_FiresOnCrossingThenStaysSilentAbove()
    {
        var m = NewMember();

        // a) пересёк порог с взведённым флагом — событие, флаг снят
        var first = GrowTo(m, Day1, Config.BeyondUniverseThreshold + 1.0); // 29
        Assert.True(first.BeyondUniverse);
        Assert.False(m.BeyondUniverseArmed);

        // b) следующий рост выше порога — тишина: флаг не взведён
        var second = GrowTo(m, Day1.AddDays(1), Config.BeyondUniverseThreshold + 2.0); // 30
        Assert.False(second.BeyondUniverse);
        Assert.False(m.BeyondUniverseArmed);
    }

    [Fact]
    public void BeyondUniverse_RearmsOnlyBelowResetThenFiresAgain()
    {
        var m = NewMember();
        GrowTo(m, Day1, 30.0); // событие сработало, флаг снят
        Assert.False(m.BeyondUniverseArmed);

        // c) отвал в «серую зону» между reset (26) и threshold (28) — не взводит
        FallTo(m, Day1.AddDays(1), 27.0);
        Assert.False(m.BeyondUniverseArmed);

        //    ...ещё отвал, уже ниже reset — взводит
        FallTo(m, Day1.AddDays(2), 25.0);
        Assert.True(m.BeyondUniverseArmed);

        // d) новый проход порога после взведения — событие снова
        var again = GrowTo(m, Day1.AddDays(3), 29.0);
        Assert.True(again.BeyondUniverse);
        Assert.False(m.BeyondUniverseArmed);
    }

    [Fact]
    public void BeyondUniverse_LandingExactlyOnThresholdFires()
    {
        var m = NewMember();
        GrowTo(m, Day1, 20.0);

        // Порог, бит-в-бит равный будущей посадке: та же double-арифметика, что в движке
        var rolls = Rolls.GrowthBy(Config, 0.08);
        var dxExact = (Config.GrowthRollMin + rolls[2] * (Config.GrowthRollMax - Config.GrowthRollMin))
                      * Config.Modes.Calm.GrowthMult;
        var landing = m.LogLength + dxExact;
        var cfg = Config with { BeyondUniverseThreshold = landing, BeyondUniverseReset = landing - 2 };

        var outcome = Assert.IsType<MeasurementOutcome.Grown>(
            m.Measure(MeasurementMode.Calm, cfg, new FakeRandom(rolls), Day1.AddDays(1)));

        Assert.Equal(landing, m.LogLength);  // посадка ровно на порог
        Assert.True(outcome.BeyondUniverse); // «≥» включает границу
        Assert.False(m.BeyondUniverseArmed);
    }

    [Fact]
    public void BeyondUniverse_FallLandingExactlyOnResetDoesNotRearm()
    {
        var m = NewMember();
        GrowTo(m, Day1, 30.0); // событие сработало, флаг снят
        Assert.False(m.BeyondUniverseArmed);

        // Reset, бит-в-бит равный будущей посадке (налог занулён, база — та же арифметика)
        var rolls = Rolls.FallBy(Config, m.LogLength, 2.5);
        var dropExact = Config.DropBaseMin + rolls[1] * (Config.DropBaseMax - Config.DropBaseMin);
        var landing = m.LogLength - dropExact;
        var cfg = Config with { BeyondUniverseReset = landing };

        Assert.IsType<MeasurementOutcome.Fallen>(
            m.Measure(MeasurementMode.Calm, cfg, new FakeRandom(rolls), Day1.AddDays(1)));

        Assert.Equal(landing, m.LogLength);  // посадка ровно на reset
        Assert.False(m.BeyondUniverseArmed); // «<» строгий: граница не взводит
    }
}
