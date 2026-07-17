using Galacdick.Domain;

namespace Galacdick.Tests;

/// <summary>
/// Тесты чистой математики GrowthEngine против канона .ai/design/gamedesign.md §4
/// и контракта порядка бросков RNG из шапки GrowthEngine.cs.
/// </summary>
public class GrowthEngineTests
{
    /// <summary>Боевой конфиг — тот же Resources/gameconfig.json, что и у бота.</summary>
    private static readonly GameConfig Config = GameConfig.Load();

    // ---------- Хазард ----------

    [Theory]
    [InlineData(10.0, 0.006)]
    [InlineData(24.0, 0.0102)]
    [InlineData(26.94, 0.0420)]
    [InlineData(28.0, 0.0765)]
    [InlineData(29.5, 0.153)]
    [InlineData(31.0, 0.2295)]
    [InlineData(33.0, 0.2813)]
    public void Hazard_MatchesReferencePoints(double x, double expected) =>
        // Реперные точки таблицы growth-algorithm.md §3
        Assert.Equal(expected, GrowthEngine.Hazard(x, Config), 1e-3);

    [Fact]
    public void Hazard_StrictlyIncreasing()
    {
        // Сигмоида + положительная база: хазард обязан строго расти на всём игровом диапазоне
        var prev = GrowthEngine.Hazard(-1.0, Config);
        for (var x = -0.5; x <= 35.0; x += 0.5)
        {
            var p = GrowthEngine.Hazard(x, Config);
            Assert.True(p > prev, $"хазард не вырос на шаге x = {x}: {p} ≤ {prev}");
            prev = p;
        }
    }

    [Fact]
    public void EffectiveHazard_AllInHitsCapExactly() =>
        // Наверху 🚀 упирается ровно в потолок hazardCap = 0.95
        Assert.Equal(Config.HazardCap, GrowthEngine.EffectiveHazard(40.0, MeasurementMode.AllIn, Config));

    [Fact]
    public void EffectiveHazard_CalmAtStartIsBase() =>
        // На старте (x = −1) сигмоида ~0 → остаётся базовый шанс 0.006
        Assert.Equal(Config.HazardBase, GrowthEngine.EffectiveHazard(-1.0, MeasurementMode.Calm, Config), 1e-6);

    // ---------- Контракт порядка бросков: рост ----------

    [Theory]
    [InlineData(MeasurementMode.Calm)]
    [InlineData(MeasurementMode.Risky)]
    [InlineData(MeasurementMode.AllIn)]
    public void Growth_ThirdRollIsGrowthFraction(MeasurementMode mode)
    {
        const double x = 10.0, f = 0.25;
        // Броски: 1) 0.5 — хазард не сработал; 2) 0.99 — джекпота нет; 3) f — доля прироста
        var rng = new FakeRandom(0.5, 0.99, f);

        var result = Assert.IsType<MeasurementResult.Growth>(GrowthEngine.Measure(x, mode, Config, rng));

        var expected = x + (Config.GrowthRollMin + f * (Config.GrowthRollMax - Config.GrowthRollMin))
                           * Config.For(mode).GrowthMult;
        Assert.Equal(expected, result.NewLogLength, 1e-12);
        Assert.Equal(x, result.OldLogLength);
        Assert.False(result.Jackpot);
        Assert.Equal(0, rng.Remaining); // ровно три броска
    }

    [Theory]
    [InlineData(MeasurementMode.Calm)]
    [InlineData(MeasurementMode.Risky)]
    [InlineData(MeasurementMode.AllIn)]
    public void Growth_SecondRollBelowChanceTriplesJackpot(MeasurementMode mode)
    {
        const double x = 10.0, f = 0.5;
        // Второй бросок 0.0 < jackpotChance любого режима → джекпот, Δx ×3
        var rng = new FakeRandom(0.5, 0.0, f);

        var result = Assert.IsType<MeasurementResult.Growth>(GrowthEngine.Measure(x, mode, Config, rng));

        var expected = x + (Config.GrowthRollMin + f * (Config.GrowthRollMax - Config.GrowthRollMin))
                           * Config.For(mode).GrowthMult * Config.JackpotMultiplier;
        Assert.True(result.Jackpot);
        Assert.Equal(expected, result.NewLogLength, 1e-12);
        Assert.Equal(0, rng.Remaining);
    }

    [Theory]
    [InlineData(MeasurementMode.Calm)]
    [InlineData(MeasurementMode.Risky)]
    [InlineData(MeasurementMode.AllIn)]
    public void Growth_DeltaStaysWithinModeBounds(MeasurementMode mode)
    {
        // Крайние броски доли прироста → Δx ровно на границах [min·mult, max·mult]
        var mult = Config.For(mode).GrowthMult;
        var atMin = Assert.IsType<MeasurementResult.Growth>(
            GrowthEngine.Measure(0.0, mode, Config, new FakeRandom(0.5, 0.99, 0.0)));
        var atMax = Assert.IsType<MeasurementResult.Growth>(
            GrowthEngine.Measure(0.0, mode, Config, new FakeRandom(0.5, 0.99, 1.0)));

        Assert.Equal(Config.GrowthRollMin * mult, atMin.Delta, 1e-12);
        Assert.Equal(Config.GrowthRollMax * mult, atMax.Delta, 1e-12);
    }

    // ---------- Контракт порядка бросков: отвал ----------

    [Fact]
    public void Fall_BelowTaxThresholdUsesExactlyTwoRolls()
    {
        const double x = 10.0, f = 0.5;
        // Броски: 1) 0.0 — отвал; 2) f — база. Налога ниже порога нет — третий бросок запрещён
        var rng = new FakeRandom(0.0, f);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(x, MeasurementMode.Calm, Config, rng));

        var expectedDrop = Config.DropBaseMin + f * (Config.DropBaseMax - Config.DropBaseMin);
        Assert.Equal(expectedDrop, result.Drop, 1e-12);
        Assert.Equal(x - expectedDrop, result.NewLogLength, 1e-12);
        Assert.Equal(0, rng.Remaining); // ровно два броска — налог не бросался
    }

    [Fact]
    public void Fall_AboveTaxThresholdAddsHeightTax()
    {
        const double x = 30.0, f2 = 0.25, f3 = 0.75;
        // Броски: 1) 0.0 — отвал; 2) f2 — база; 3) f3 — налог на высоту
        var rng = new FakeRandom(0.0, f2, f3);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(x, MeasurementMode.Calm, Config, rng));

        var expectedDrop = Config.DropBaseMin + f2 * (Config.DropBaseMax - Config.DropBaseMin)
                           + (x - Config.DropTaxThreshold)
                           * (Config.DropTaxMin + f3 * (Config.DropTaxMax - Config.DropTaxMin));
        Assert.Equal(expectedDrop, result.Drop, 1e-12);
        Assert.Equal(x - expectedDrop, result.NewLogLength, 1e-12);
        Assert.Equal(0, rng.Remaining);
    }

    [Fact]
    public void Fall_ExactlyAtTaxThresholdSkipsTaxRoll()
    {
        const double f = 0.5;
        // Отвал ровно на пороге x == dropTaxThreshold: налог включается строго ВЫШЕ порога.
        // Даём ровно два броска: мутация «>» → «≥» затребует третий и уронит тест исключением FakeRandom
        var rng = new FakeRandom(0.0, f);

        var result = Assert.IsType<MeasurementResult.Fall>(
            GrowthEngine.Measure(Config.DropTaxThreshold, MeasurementMode.Calm, Config, rng));

        var expectedDrop = Config.DropBaseMin + f * (Config.DropBaseMax - Config.DropBaseMin);
        Assert.Equal(expectedDrop, result.Drop, 1e-12);
        Assert.Equal(0, rng.Remaining); // ровно два броска — налог не бросался
    }

    // ---------- Пол и обнуление ----------

    [Fact]
    public void Fall_ClampsToFloorAndZeroes()
    {
        // Максимальная база (f = 1.0) с x = −0.5 гарантированно пробивает пол −1
        var rng = new FakeRandom(0.0, 1.0);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(-0.5, MeasurementMode.Calm, Config, rng));

        Assert.Equal(Config.StartLogLength, result.NewLogLength);
        Assert.Equal(FallSeverity.Zeroed, result.Severity);
        Assert.True(result.Zeroed);
    }

    [Fact]
    public void Fall_FromFloorStaysOnFloor()
    {
        // Отвал со стартовых 10 см — остаёмся на полу, всё равно «обнуление»
        var rng = new FakeRandom(0.0, 0.0);

        var result = Assert.IsType<MeasurementResult.Fall>(
            GrowthEngine.Measure(Config.StartLogLength, MeasurementMode.Calm, Config, rng));

        Assert.Equal(Config.StartLogLength, result.NewLogLength);
        Assert.Equal(FallSeverity.Zeroed, result.Severity);
        Assert.True(result.Zeroed);
    }

    // ---------- Границы тяжести ----------

    [Theory]
    [InlineData(2.99, FallSeverity.Light)]
    [InlineData(3.01, FallSeverity.Heavy)]
    [InlineData(5.99, FallSeverity.Heavy)]
    [InlineData(6.01, FallSeverity.Catastrophic)]
    public void Fall_SeverityFollowsDropThresholds(double targetDrop, FallSeverity expected)
    {
        // x = 20: налога нет, пол далеко. FakeRandom не ограничен [0, 1),
        // поэтому долей f дотягиваем базу и до D > dropBaseMax
        const double x = 20.0;
        var f = (targetDrop - Config.DropBaseMin) / (Config.DropBaseMax - Config.DropBaseMin);
        var rng = new FakeRandom(0.0, f);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(x, MeasurementMode.Calm, Config, rng));

        Assert.Equal(targetDrop, result.Drop, 1e-9);
        Assert.Equal(expected, result.Severity);
    }

    [Fact]
    public void Fall_DropExactlyAtHeavyThresholdIsHeavy()
    {
        // Порог ставим в точное double-значение Drop, которое вернёт движок при этих бросках
        // (та же арифметика: base = min + f·(max − min)) — попадаем в границу бит-в-бит.
        // Формулу движка тут не перепроверяем (она запинена тестами выше) —
        // тестируется только включающая семантика «3 ≤ D» на самой границе
        const double x = 20.0, f = 0.5;
        var threshold = Config.DropBaseMin + f * (Config.DropBaseMax - Config.DropBaseMin);
        var config = Config with { FallHeavyThreshold = threshold };
        var rng = new FakeRandom(0.0, f);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(x, MeasurementMode.Calm, config, rng));

        Assert.Equal(threshold, result.Drop); // граница достигнута точно, без допуска
        Assert.Equal(FallSeverity.Heavy, result.Severity); // D == порог → уже «тяжёлый»
    }

    [Fact]
    public void Fall_DropExactlyAtCatastrophicThresholdIsCatastrophic()
    {
        // Симметрично Heavy: включающая граница «6 ≤ D» — D ровно на пороге уже катастрофа
        const double x = 20.0, f = 0.9;
        var threshold = Config.DropBaseMin + f * (Config.DropBaseMax - Config.DropBaseMin);
        var config = Config with { FallCatastrophicThreshold = threshold };
        var rng = new FakeRandom(0.0, f);

        var result = Assert.IsType<MeasurementResult.Fall>(GrowthEngine.Measure(x, MeasurementMode.Calm, config, rng));

        Assert.Equal(threshold, result.Drop); // граница достигнута точно, без допуска
        Assert.Equal(FallSeverity.Catastrophic, result.Severity);
    }

    // ---------- Статистический смоук ----------

    [Fact]
    public void Statistics_SmokeAtStartCalm()
    {
        // 200 000 независимых замеров с x = −1 в спокойном режиме, фиксированный сид
        const int n = 200_000;
        var rng = new Random(123);
        int falls = 0, growths = 0, jackpots = 0, plainGrowths = 0;
        var plainDxSum = 0.0;

        for (var i = 0; i < n; i++)
        {
            switch (GrowthEngine.Measure(-1.0, MeasurementMode.Calm, Config, rng))
            {
                case MeasurementResult.Fall:
                    falls++;
                    break;
                case MeasurementResult.Growth g:
                    growths++;
                    if (g.Jackpot) jackpots++;
                    else
                    {
                        plainGrowths++;
                        plainDxSum += g.Delta;
                    }
                    break;
            }
        }

        Assert.InRange((double)falls / n, 0.004, 0.008);            // база хазарда ≈ 0.006
        Assert.InRange(plainDxSum / plainGrowths, 0.0755, 0.0775);  // средний Δx ≈ 0.0765
        Assert.InRange((double)jackpots / growths, 0.012, 0.018);   // шанс джекпота ≈ 0.015
    }
}
