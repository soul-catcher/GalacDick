using Galacdick.Domain;
using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>
/// Выбор объекта-сравнения (phrases-algorithm.md §6): ratio-окно 1–30, деградация в null
/// на щели шкалы, рендер числа (&lt; 3 — один знак, ≥ 3 — целое) и кольцо анти-повтора.
/// </summary>
public class ComparisonPickerTests
{
    private static readonly GameConfig Config = GameConfig.Load();

    private static Member NewMember() =>
        Member.Create(-1001, 42, "Космонавт", Config, new DateTime(2026, 7, 17, 12, 0, 0, DateTimeKind.Utc));

    private static ComparisonEntry Entry(string id, double meters, PluralForms plural) => new()
    {
        Id = id,
        Name = plural.One,
        Meters = meters,
        Category = "тест",
        Plural = plural,
    };

    private static readonly PluralForms Beam =
        new() { One = "балка", Few = "балки", Many = "балок", Fractional = "балки" };

    private static readonly PluralForms Tower =
        new() { One = "башня", Few = "башни", Many = "башен" };

    /// <summary>Мини-каталог со щелью: 1 м и 1000 км — между ними зона без кандидатов.</summary>
    private static ComparisonPicker GappyPicker() =>
        new([Entry("beam-1m", 1.0, Beam), Entry("tower-1000km", 1.0e6, Tower)]);

    [Fact]
    public void Pick_GapInScale_ReturnsNullWithoutRngOrRing()
    {
        var member = NewMember();

        // 100 м: балка даёт ratio 100 (> 30), башня — 1e−4 (< 1) — кандидатов нет.
        // Пустой FakeRandom заодно доказывает: null возвращается до единого броска
        var result = GappyPicker().Pick(2.0, member, new FakeRandom());

        Assert.Null(result);
        Assert.Empty(member.RecentComparisonIds); // щель не засоряет кольцо
    }

    [Fact]
    public void Pick_RatioWindow_AdmitsOnlyObjectsWithin1To30()
    {
        var member = NewMember();
        var picker = new ComparisonPicker([Entry("beam", 10.0, Beam), Entry("tower", 1000.0, Tower)]);
        var rng = new FakeRandom(0.5);

        // 150 м: балка — ratio 15 (в окне), башня — 0.15 (вне) → выбор безальтернативен
        var result = picker.Pick(Math.Log10(150.0), member, rng);

        Assert.Equal("15 балок", result); // ≥ 3 — целое число, many-форма
        Assert.Equal(0, rng.Remaining);   // ровно один бросок взвешенного выбора
        Assert.Equal(new[] { "beam" }, member.RecentComparisonIds); // выбор запомнен в кольце
    }

    [Fact]
    public void Pick_SmallRatio_RenderedWithOneDecimalAndFractionalForm()
    {
        var picker = new ComparisonPicker([Entry("beam", 10.0, Beam), Entry("tower", 1000.0, Tower)]);

        // 15 м: ratio 1.5 → один знак после запятой, дробная форма склонения
        Assert.Equal("1,5 балки", picker.Pick(Math.Log10(15.0), NewMember(), new FakeRandom(0.5)));
    }

    [Fact]
    public void Pick_RatioExactlyOne_IsAdmitted() =>
        // 10 м на объекте 10 м: ratio ровно 1.0 — нижняя граница окна включается
        Assert.Equal("1 балка", new ComparisonPicker([Entry("beam", 10.0, Beam)])
            .Pick(1.0, NewMember(), new FakeRandom(0.5)));

    [Fact]
    public void Pick_RealCatalog_CoversGameScalesAndFadesAtEdges()
    {
        var catalog = PhraseCatalog.Load();
        var picker = new ComparisonPicker(catalog.Comparisons);

        // 1 м — внутри шкалы: кандидат обязан найтись
        Assert.NotNull(picker.Pick(0.0, NewMember(), new Random(1)));
        // 1 мм — ниже щели: мельче муравья (6 мм) объектов нет, все ratio < 1
        Assert.Null(picker.Pick(-3.0, NewMember(), new FakeRandom()));
        // 1e31 м — выше крупнейшего объекта (3.4e28 м) более чем в 30 раз
        Assert.Null(picker.Pick(31.0, NewMember(), new FakeRandom()));
    }
}
