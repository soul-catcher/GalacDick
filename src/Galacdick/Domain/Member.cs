using System.Diagnostics;

namespace Galacdick.Domain;

/// <summary>
/// Агрегат «игрок в чате»: размер, кулдаун, статистика, гистерезис «за пределами».
/// Ключ — (ChatId, UserId): свой член в каждой группе (диздок §1); в личке ChatId лички.
/// Вся игровая логика замера — здесь; чистая математика — в <see cref="GrowthEngine"/>.
/// </summary>
public sealed class Member
{
    public long ChatId { get; private set; }
    public long UserId { get; private set; }

    /// <summary>Кеш имени для /top и событийных сообщений; обновляется при каждом контакте.</summary>
    public string DisplayName { get; private set; } = "";

    /// <summary>x = log10(длины в метрах) — единственная игровая величина.</summary>
    public double LogLength { get; private set; }

    /// <summary>Личный рекорд — пища для фраз («это твой максимум!»), не отдельный рейтинг.</summary>
    public double MaxLogLength { get; private set; }

    /// <summary>Игровые сутки последнего замера (календарный день таймзоны конфига).</summary>
    public DateOnly? LastMeasuredOn { get; private set; }

    /// <summary>true — событие «улетел за пределы» взведено; сбрасывается при срабатывании,
    /// взводится заново после спуска ниже beyondUniverseReset (гистерезис, диздок §5).</summary>
    public bool BeyondUniverseArmed { get; private set; }

    public int TotalMeasurements { get; private set; }
    public int TotalFalls { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Кольца анти-повтора (phrases-algorithm.md §4); наполняет слой фраз.</summary>
    public List<string> RecentPhraseIds { get; private set; } = [];
    public List<string> RecentComparisonIds { get; private set; } = [];

    private Member() { } // EF Core

    public static Member Create(long chatId, long userId, string displayName, GameConfig config, DateTime nowUtc) => new()
    {
        ChatId = chatId,
        UserId = userId,
        DisplayName = displayName,
        LogLength = config.StartLogLength,
        MaxLogLength = config.StartLogLength,
        BeyondUniverseArmed = true,
        CreatedAtUtc = nowUtc,
    };

    public void Rename(string displayName) => DisplayName = displayName;

    /// <summary>Подтверждённый /cut. Новый замер делает старую кнопку недействительной.
    /// Добровольный сброс сохраняет статистику, рекорд и дату последнего замера.</summary>
    public MeasurementOutcome.Cut? Cut(GameConfig config, int expectedMeasurements)
    {
        if (TotalMeasurements != expectedMeasurements || LogLength <= config.StartLogLength)
            return null;

        var old = LogLength;
        LogLength = config.StartLogLength;
        BeyondUniverseArmed = true;
        return new MeasurementOutcome.Cut(old, LogLength);
    }

    /// <summary>Анти-повтор фраз: кольцо последних ~25 id (phrases-algorithm.md §4).</summary>
    public void RememberPhrase(string id) => Remember(RecentPhraseIds, id, 25);

    /// <summary>Анти-повтор сравнений: кольцо последних ~15 id.</summary>
    public void RememberComparison(string id) => Remember(RecentComparisonIds, id, 15);

    private static void Remember(List<string> ring, string id, int cap)
    {
        ring.Remove(id); // повтор уезжает в хвост, а не дублируется
        ring.Add(id);
        while (ring.Count > cap) ring.RemoveAt(0);
    }

    /// <summary>
    /// Одна попытка замера в игровые сутки <paramref name="today"/>.
    /// Кулдаун ничего не тратит и не мутирует; повторный вызов безопасен.
    /// Сравнение «≥» переживает перевод часов назад: день из будущего тоже кулдаун.
    /// <paramref name="enforceCooldown"/> false — суточный лимит не действует (личка с ботом,
    /// диздок §1); остальная механика замера не отличается.
    /// </summary>
    public MeasurementOutcome Measure(MeasurementMode mode, GameConfig config, Random rng, DateOnly today,
        bool enforceCooldown = true)
    {
        if (enforceCooldown && LastMeasuredOn is { } last && last >= today)
            return new MeasurementOutcome.Cooldown(last);

        LastMeasuredOn = today;
        TotalMeasurements++;

        var result = GrowthEngine.Measure(LogLength, mode, config, rng);
        LogLength = result.NewLogLength;

        switch (result)
        {
            case MeasurementResult.Growth growth:
                var beyond = BeyondUniverseArmed && growth.NewLogLength >= config.BeyondUniverseThreshold;
                if (beyond) BeyondUniverseArmed = false;
                var newRecord = growth.NewLogLength > MaxLogLength;
                if (newRecord) MaxLogLength = growth.NewLogLength;
                return new MeasurementOutcome.Grown(growth, beyond, newRecord);

            case MeasurementResult.Fall fall:
                TotalFalls++;
                if (!BeyondUniverseArmed && fall.NewLogLength < config.BeyondUniverseReset)
                    BeyondUniverseArmed = true;
                return new MeasurementOutcome.Fallen(fall);

            default:
                throw new UnreachableException($"Неизвестный результат замера: {result.GetType()}");
        }
    }
}
