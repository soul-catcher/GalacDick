using Galacdick.Domain;
using Galacdick.Messaging;

namespace Galacdick.Telegram;

/// <summary>Срез короля чата (топ-1) на момент до/после замера.</summary>
public readonly record struct KingSnapshot(long UserId, string Name, double LogLength);

/// <summary>
/// Детект событий чата (диздок §5): сравнение топ-1 до и после замера.
/// Чистая логика без Telegram и БД — тестируется напрямую.
/// </summary>
public static class ChatEventDetector
{
    public static IReadOnlyList<ChatEvent> Detect(
        KingSnapshot? kingBefore, KingSnapshot? kingAfter, long actorId, MeasurementOutcome outcome)
    {
        var events = new List<ChatEvent>();

        // Отвал лидера: мерился действующий король и у него отвалилось
        if (outcome is MeasurementOutcome.Fallen fallen && kingBefore?.UserId == actorId)
            events.Add(new ChatEvent.LeaderFell(
                kingBefore.Value.Name, fallen.Result.OldLogLength, fallen.Result.NewLogLength));

        // Свержение короля: топ-1 сменился (в т.ч. вследствие отвала лидера — двойная драма)
        if (kingBefore is { } before && kingAfter is { } after && after.UserId != before.UserId)
            events.Add(new ChatEvent.KingOverthrown(before.Name, after.Name, after.LogLength));

        return events;
    }
}
