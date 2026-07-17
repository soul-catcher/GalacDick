namespace Galacdick.Messaging;

/// <summary>
/// Событие уровня чата (диздок §5) — детектит телеграм-слой сравнением короля до/после
/// замера, собирает в текст <see cref="PhraseEngine.ComposeEvent"/>.
/// </summary>
public abstract record ChatEvent
{
    /// <summary>Свержение короля: сменился топ-1 чата.</summary>
    public sealed record KingOverthrown(string OldKing, string NewKing, double NewKingLogLength) : ChatEvent;

    /// <summary>Отвал лидера: у топ-1 чата отвалился — главный момент злорадства.</summary>
    public sealed record LeaderFell(string Name, double OldLogLength, double NewLogLength) : ChatEvent;
}
