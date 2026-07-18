using Galacdick.Domain;
using Microsoft.EntityFrameworkCore;

namespace Galacdick.Data;

/// <summary>
/// EF Core контекст: PostgreSQL (Npgsql), единственный агрегат <see cref="Member"/>
/// (architecture.md §4). Продакшн-контекст создаётся через <see cref="CreateProduction"/>.
/// </summary>
public sealed class BotDbContext(DbContextOptions<BotDbContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();

    /// <summary>Строка подключения: env GALACDICK_DB_CONNECTION, иначе локальный сервер
    /// через unix-сокет (peer-auth под текущим пользователем ОС), БД galacdick.</summary>
    public static string ResolveConnectionString() =>
        Environment.GetEnvironmentVariable("GALACDICK_DB_CONNECTION")
        ?? "Host=/var/run/postgresql;Database=galacdick";

    public static BotDbContext CreateProduction() => new(
        new DbContextOptionsBuilder<BotDbContext>()
            .UseNpgsql(ResolveConnectionString())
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
        // примитивные коллекции у Npgsql — нативные массивы text[], конфиг не нужен.
    }
}
