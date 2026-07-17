using Galacdick.Domain;
using Microsoft.EntityFrameworkCore;

namespace Galacdick.Data;

/// <summary>
/// Запросы к участникам чата. Порядок везде детерминирован: по убыванию длины,
/// при равенстве — по UserId, чтобы /top и детект событий «свержение короля» /
/// «отвал лидера» (сравнение топ-1 до и после замера) не мигали на равных длинах.
/// </summary>
public static class MemberQueries
{
    public static ValueTask<Member?> FindMemberAsync(this BotDbContext db, long chatId, long userId,
        CancellationToken ct = default)
        => db.Members.FindAsync([chatId, userId], ct);

    /// <summary>Топ чата для /top: длиннейшие сверху.</summary>
    public static Task<List<Member>> TopOfChatAsync(this BotDbContext db, long chatId, int count,
        CancellationToken ct = default)
        => RankedByLength(db, chatId).Take(count).ToListAsync(ct);

    /// <summary>Текущий №1 чата (null — чат пуст); те же правила, что и в топе.</summary>
    public static Task<Member?> KingOfChatAsync(this BotDbContext db, long chatId,
        CancellationToken ct = default)
        => RankedByLength(db, chatId).FirstOrDefaultAsync(ct);

    private static IOrderedQueryable<Member> RankedByLength(BotDbContext db, long chatId)
        => db.Members
            .Where(m => m.ChatId == chatId)
            .OrderByDescending(m => m.LogLength)
            .ThenBy(m => m.UserId);
}
