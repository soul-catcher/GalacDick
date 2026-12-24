using Galacdick.Data;
using Galacdick.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Galacdick.Tests;

/// <summary>
/// Слой данных на настоящем PostgreSQL (временная БД на том же сервере, своя на каждый тест):
/// миграции, roundtrip маппинга Member (включая кольца-списки как text[]-массивы Npgsql),
/// составной ключ (ChatId, UserId) и детерминированный порядок запросов топа.
/// InMemory-провайдер не используется намеренно — он не ловит проблем реального Postgres.
/// </summary>
public sealed partial class PersistenceTests : IDisposable
{
    private static readonly GameConfig Config = GameConfig.Load();
    private static readonly DateTime NowUtc = new(2026, 7, 17, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day1 = new(2026, 7, 17);

    private readonly string _dbName = $"galacdick_test_{Guid.NewGuid():N}";

    /// <summary>Тот же сервер, что и у продакшн-контекста, но своя БД и без пула:
    /// соединения закрываются по-настоящему, БД свободна для DROP в Dispose.</summary>
    private string ConnectionString(string dbName) =>
        new NpgsqlConnectionStringBuilder(BotDbContext.ResolveConnectionString())
        {
            Database = dbName,
            Pooling = false,
        }.ConnectionString;

    private BotDbContext CreateContext() => new(
        new DbContextOptionsBuilder<BotDbContext>()
            .UseNpgsql(ConnectionString(_dbName))
            .Options);

    private BotDbContext CreateMigratedContext()
    {
        var db = CreateContext();
        db.Database.Migrate(); // заодно создаёт саму БД, если её ещё нет
        return db;
    }

    public void Dispose()
    {
        // Служебная БД postgres — чтобы дропнуть тестовую; FORCE добивает висячие соединения
        using var conn = new NpgsqlConnection(ConnectionString("postgres"));
        conn.Open();
        using var drop = new NpgsqlCommand($"""DROP DATABASE IF EXISTS "{_dbName}" WITH (FORCE);""", conn);
        drop.ExecuteNonQuery();
    }

    /// <summary>Участник с нужной длиной — одним детерминированным ростом, без обхода сеттеров.</summary>
    private static Member MemberWithLength(long chatId, long userId, string name, double x)
    {
        var m = Member.Create(chatId, userId, name, Config, NowUtc);
        m.Measure(MeasurementMode.Calm, Config,
            new FakeRandom(Rolls.GrowthBy(Config, x - m.LogLength)), Day1);
        return m;
    }

    // ---------- Миграции ----------

    [Fact]
    public void Migrate_CreatesDatabaseAndSchemaFromScratch()
    {
        using var db = CreateContext();

        db.Database.Migrate();

        Assert.Empty(db.Members); // БД и таблица созданы, таблица пуста — запрос не падает
    }

    // ---------- Roundtrip агрегата ----------

    [Fact]
    public async Task Member_RoundtripsAllFieldsThroughFreshContext()
    {
        var m = Member.Create(-1001, 42, "Космонавт", Config, NowUtc);
        // Пара замеров: заполняем LastMeasuredOn, счётчики и снимаем флаг гистерезиса —
        // roundtrip проверяем на неумолчальных значениях
        Assert.IsType<MeasurementOutcome.Grown>(m.Measure(MeasurementMode.Calm, Config,
            new FakeRandom(Rolls.GrowthBy(Config, 30.0 - m.LogLength)), Day1));
        Assert.IsType<MeasurementOutcome.Fallen>(m.Measure(MeasurementMode.Calm, Config,
            new FakeRandom(Rolls.FallBy(Config, m.LogLength, 3.0)), Day1.AddDays(1)));
        m.RecentPhraseIds.AddRange(["ph-1", "ph-2"]);
        m.RecentComparisonIds.Add("cmp-1");

        using (var db = CreateMigratedContext())
        {
            db.Members.Add(m);
            await db.SaveChangesAsync();
        }

        using var fresh = CreateMigratedContext();
        var loaded = await fresh.FindMemberAsync(-1001, 42);

        Assert.NotNull(loaded);
        Assert.Equal(m.DisplayName, loaded.DisplayName);
        Assert.Equal(m.LogLength, loaded.LogLength);
        Assert.Equal(m.MaxLogLength, loaded.MaxLogLength);
        Assert.Equal(Day1.AddDays(1), loaded.LastMeasuredOn);
        Assert.False(loaded.BeyondUniverseArmed); // снятый флаг пережил сохранение
        Assert.Equal(2, loaded.TotalMeasurements);
        Assert.Equal(1, loaded.TotalFalls);
        Assert.Equal(NowUtc, loaded.CreatedAtUtc);
        Assert.Equal(new[] { "ph-1", "ph-2" }, loaded.RecentPhraseIds);
        Assert.Equal(new[] { "cmp-1" }, loaded.RecentComparisonIds);
    }

    // ---------- Составной ключ ----------

    [Fact]
    public async Task CompositeKey_SeparatesPlayersByChatAndUser()
    {
        // Два игрока в каждом из двух чатов: у одного игрока — свой член в каждом чате
        using (var db = CreateMigratedContext())
        {
            db.Members.AddRange(
                Member.Create(1, 100, "Первый в чате 1", Config, NowUtc),
                Member.Create(1, 200, "Второй в чате 1", Config, NowUtc),
                Member.Create(2, 100, "Первый в чате 2", Config, NowUtc),
                Member.Create(2, 200, "Второй в чате 2", Config, NowUtc));
            await db.SaveChangesAsync();
        }

        using var fresh = CreateMigratedContext();
        Assert.Equal(4, await fresh.Members.CountAsync()); // четыре независимые строки
        Assert.Equal("Первый в чате 1", (await fresh.FindMemberAsync(1, 100))!.DisplayName);
        Assert.Equal("Второй в чате 1", (await fresh.FindMemberAsync(1, 200))!.DisplayName);
        Assert.Equal("Первый в чате 2", (await fresh.FindMemberAsync(2, 100))!.DisplayName);
        Assert.Equal("Второй в чате 2", (await fresh.FindMemberAsync(2, 200))!.DisplayName);
        Assert.Null(await fresh.FindMemberAsync(3, 100)); // в чужом чате игрока нет
    }

    // ---------- Топ чата ----------

    [Fact]
    public async Task TopOfChat_OrdersByLengthDescWithLimitAndUserIdTieBreak()
    {
        const long chat = 10;
        using (var db = CreateMigratedContext())
        {
            // Ничья у UserId 1 и 2: одинаковые броски → бит-в-бит равные LogLength
            db.Members.AddRange(
                MemberWithLength(chat, 5, "Средний", 10.0),
                MemberWithLength(chat, 3, "Король", 20.0),
                MemberWithLength(chat, 2, "Ничья-Б", 5.0),
                MemberWithLength(chat, 1, "Ничья-А", 5.0),
                MemberWithLength(chat + 1, 9, "Чужой чат", 30.0)); // не должен просочиться
            await db.SaveChangesAsync();
        }

        using var fresh = CreateMigratedContext();

        var top3 = await fresh.TopOfChatAsync(chat, 3);
        // Убывание длины, лимит 3; при ничьей 5.0 первым идёт меньший UserId
        Assert.Equal(new long[] { 3, 5, 1 }, top3.Select(m => m.UserId).ToArray());

        var all = await fresh.TopOfChatAsync(chat, 10);
        Assert.Equal(new long[] { 3, 5, 1, 2 }, all.Select(m => m.UserId).ToArray());

        var king = await fresh.KingOfChatAsync(chat);
        Assert.Equal(3, king!.UserId);
    }

    [Fact]
    public async Task KingOfChat_EmptyChatIsNull()
    {
        using var db = CreateMigratedContext();

        Assert.Null(await db.KingOfChatAsync(999));
    }
}
