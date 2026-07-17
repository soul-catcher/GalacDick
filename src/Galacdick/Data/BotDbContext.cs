using Galacdick.Domain;
using Microsoft.EntityFrameworkCore;

namespace Galacdick.Data;

/// <summary>
/// EF Core контекст: SQLite, единственный агрегат <see cref="Member"/> (architecture.md §4).
/// Продакшн-контекст создаётся через <see cref="CreateProduction"/>; WAL включается
/// в Program.cs сразу после миграции.
/// </summary>
public sealed class BotDbContext(DbContextOptions<BotDbContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();

    /// <summary>Путь к файлу БД: env GALACDICK_DB_PATH, иначе galacdick.db рядом с ботом.</summary>
    public static string ResolveDbPath() =>
        Environment.GetEnvironmentVariable("GALACDICK_DB_PATH")
        ?? Path.Combine(AppContext.BaseDirectory, "galacdick.db");

    public static BotDbContext CreateProduction() => new(
        new DbContextOptionsBuilder<BotDbContext>()
            .UseSqlite($"Data Source={ResolveDbPath()}")
            .Options);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var member = modelBuilder.Entity<Member>();
        member.ToTable("members");
        member.HasKey(m => new { m.ChatId, m.UserId });
        member.Property(m => m.DisplayName).HasMaxLength(128);
        // Топ чата (/top, детект «свержение короля» / «отвал лидера») — без полного скана.
        member.HasIndex(m => new { m.ChatId, m.LogLength });
        // Кольца анти-повтора (RecentPhraseIds/RecentComparisonIds) маппятся сами:
        // примитивные коллекции EF 10 — JSON-текст в колонках SQLite, конфиг не нужен.
    }
}
