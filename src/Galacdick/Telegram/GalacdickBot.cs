using Galacdick.Data;
using Galacdick.Domain;
using Galacdick.Messaging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace Galacdick.Telegram;

/// <summary>
/// Роутинг апдейтов: /grow (клавиатура режимов) /cut /top /help + callback кнопок.
/// Обработка последовательная (event-based polling), контекст БД — на операцию.
/// </summary>
public sealed class GalacdickBot(TelegramBotClient bot, User me, GameConfig config, PhraseCatalog catalog,
    Func<BotDbContext>? createContext = null)
{
    private readonly Func<BotDbContext> _createContext = createContext ?? BotDbContext.CreateProduction;
    private readonly PhraseEngine _engine = new(catalog, Random.Shared);

    public async Task OnError(Exception exception, HandleErrorSource source)
    {
        Console.WriteLine($"[{DateTime.UtcNow:O}] Ошибка ({source}): {exception.Message}");
        await Task.Delay(2000); // передышка при сетевых сбоях, как в примерах Telegram.Bot
    }

    public async Task OnMessage(Message msg, UpdateType type)
    {
        if (type != UpdateType.Message)
            return; // редактирование старого «/grow» — не команда, а флуд-вектор
        if (msg.Text is not { } text || msg.From is not { } user || !text.StartsWith('/'))
            return;

        var space = text.IndexOf(' ');
        if (space < 0) space = text.Length;
        var command = text[..space].ToLowerInvariant();
        if (command.LastIndexOf('@') is > 0 and int at)
        {
            // адресная команда /grow@bot: чужого бота игнорируем
            if (!command[(at + 1)..].Equals(me.Username, StringComparison.OrdinalIgnoreCase))
                return;
            command = command[..at];
        }

        switch (command)
        {
            case "/grow": await OnGrow(msg, user); break;
            case "/grow_safe": await OnGrowShortcut(msg, user, MeasurementMode.Calm); break;
            case "/grow_risk": await OnGrowShortcut(msg, user, MeasurementMode.Risky); break;
            case "/grow_allin": await OnGrowShortcut(msg, user, MeasurementMode.AllIn); break;
            case "/cut": await OnCut(msg, user); break;
            case "/top": await OnTop(msg); break;
            case "/help" or "/start": await bot.SendMessage(msg.Chat, _engine.Help(), messageThreadId: TopicOf(msg)); break;
        }
    }

    public async Task OnUpdate(Update update)
    {
        if (update is { CallbackQuery: { } callback })
            await OnCallback(callback);
    }

    // ---------- /grow ----------

    private async Task OnGrow(Message msg, User user)
    {
        using var db = _createContext();
        var member = await db.FindMemberAsync(msg.Chat.Id, user.Id);

        if (EnforcesCooldown(msg.Chat) && member is not null
            && member.LastMeasuredOn is { } last && last >= GameDay.Today(config))
        {
            // кулдаун — отказ сразу, клавиатуру не показываем
            var refusal = _engine.ComposeMeasurement(member, new MeasurementOutcome.Cooldown(last));
            await db.SaveChangesAsync(); // кольцо анти-повтора
            await bot.SendMessage(msg.Chat, refusal, messageThreadId: TopicOf(msg));
            return;
        }

        var greeting = member is null ? catalog.Misc["firstMeasure"] + "\n\n" : "";
        await bot.SendMessage(msg.Chat, $"{greeting}{DisplayNameOf(user)}, выбирай режим замера:",
            messageThreadId: TopicOf(msg), replyMarkup: ModeKeyboard(user.Id));
    }

    private static InlineKeyboardMarkup ModeKeyboard(long userId) => new(new[]
    {
        new[] { InlineKeyboardButton.WithCallbackData("🍆 Спокойно замерить", $"grow:{userId}:calm") },
        new[] { InlineKeyboardButton.WithCallbackData("🎲 Рискнуть", $"grow:{userId}:risky") },
        new[] { InlineKeyboardButton.WithCallbackData("🚀 Всё или ничего", $"grow:{userId}:allin") },
    });

    // ---------- шорткаты /grow_safe /grow_risk /grow_allin ----------

    /// <summary>Замер мимо клавиатуры; кулдаун — той же отказ-фразой, что и /grow.</summary>
    private async Task OnGrowShortcut(Message msg, User user, MeasurementMode mode)
    {
        var reply = await MeasureAsync(msg.Chat, user, mode, composeRefusal: true);
        await bot.SendMessage(msg.Chat, reply.Text!, messageThreadId: TopicOf(msg));
        if (reply.Outcome is null)
            return; // кулдаун — событий не бывает

        foreach (var evt in await ComposeEventsAsync(msg.Chat.Id, reply.KingBefore, user.Id, reply.Outcome))
            await bot.SendMessage(msg.Chat, evt, messageThreadId: TopicOf(msg));
    }

    // ---------- /cut ----------

    // Одно активное подтверждение на игрока в чате. Старые кнопки после рестарта безвредны.
    private readonly OrderedDictionary<(long ChatId, long UserId), (int MessageId, int Measurements)>
        _pendingCuts = new();

    private async Task OnCut(Message msg, User user)
    {
        using var db = _createContext();
        var member = await db.FindMemberAsync(msg.Chat.Id, user.Id);
        var start = catalog.Formatter.Format(config.StartLogLength);
        if (member is null || member.LogLength <= config.StartLogLength)
        {
            var text = member is null ? catalog.Misc["cutFirst"] : _engine.CutAtMinimum(DisplayNameOf(user), start);
            await bot.SendMessage(msg.Chat, text, messageThreadId: TopicOf(msg));
            return;
        }

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData($"✂️ Срезать до {start}", $"cut:{user.Id}:yes") },
            new[] { InlineKeyboardButton.WithCallbackData("Оставить как есть", $"cut:{user.Id}:no") },
        });
        var textPrompt = _engine.CutPrompt(DisplayNameOf(user), member.LogLength, start);
        var prompt = await bot.SendMessage(msg.Chat, textPrompt, messageThreadId: TopicOf(msg), replyMarkup: keyboard);

        var key = (msg.Chat.Id, user.Id);
        _pendingCuts.Remove(key);
        _pendingCuts.Add(key, (prompt.Id, member.TotalMeasurements));
        if (_pendingCuts.Count > 256) _pendingCuts.RemoveAt(0);
    }

    private async Task OnCutCallback(CallbackQuery callback, Message message, bool confirm)
    {
        var user = callback.From;
        var key = (message.Chat.Id, user.Id);
        if (!_pendingCuts.TryGetValue(key, out var pending) || pending.MessageId != message.Id)
        {
            await bot.AnswerCallbackQuery(callback.Id, Toast(catalog.Misc["cutExpired"]));
            return;
        }

        _pendingCuts.Remove(key);
        await bot.AnswerCallbackQuery(callback.Id);
        if (!confirm)
        {
            await ReplaceKeyboardAsync(message, _engine.CutCancelled(DisplayNameOf(user)));
            return;
        }

        using var db = _createContext();
        var member = await db.FindMemberAsync(message.Chat.Id, user.Id);
        var kingBefore = Snapshot(await db.KingOfChatAsync(message.Chat.Id));
        if (member is null || member.Cut(config, pending.Measurements) is not { } cut)
        {
            await ReplaceKeyboardAsync(message, catalog.Misc["cutChanged"]);
            return;
        }

        member.Rename(DisplayNameOf(user));
        var text = _engine.ComposeMeasurement(member, cut);
        await db.SaveChangesAsync();
        await ReplaceKeyboardAsync(message, text);
        foreach (var evt in await ComposeEventsAsync(message.Chat.Id, kingBefore, user.Id, cut))
            await bot.SendMessage(message.Chat, evt, messageThreadId: TopicOf(message));
    }

    // ---------- callback кнопок ----------

    /// <summary>Кольцо отработавших клавиатур — только для лички: там кулдаун не гасит
    /// даблклик, и второй тап дал бы второй замер + edit затёр бы текст первого результата.
    /// Одна клавиатура = один замер. В группах не нужно: даблклик поглощает кулдаун.
    /// Обработка апдейтов последовательная — синхронизация не требуется.</summary>
    private readonly HashSet<(long ChatId, int MessageId)> _consumedKeyboards = [];
    private readonly Queue<(long ChatId, int MessageId)> _consumedKeyboardsOrder = new();

    private bool TryConsumeKeyboard(long chatId, int messageId)
    {
        if (!_consumedKeyboards.Add((chatId, messageId)))
            return false;
        _consumedKeyboardsOrder.Enqueue((chatId, messageId));
        while (_consumedKeyboardsOrder.Count > 256)
            _consumedKeyboards.Remove(_consumedKeyboardsOrder.Dequeue());
        return true;
    }

    private async Task OnCallback(CallbackQuery callback)
    {
        if (callback.Data?.Split(':') is not [var command, var ownerIdText, var modeText]
            || command is not ("grow" or "cut")
            || (command == "cut" && modeText is not ("yes" or "no"))
            || !long.TryParse(ownerIdText, out var ownerId)
            || callback.Message is not { } message)
        {
            await bot.AnswerCallbackQuery(callback.Id);
            return;
        }

        if (callback.From.Id != ownerId)
        {
            // чужая кнопка: осадить тостом, клавиатуру не трогаем
            var name = DisplayNameOf(callback.From);
            var refusal = command == "cut" ? _engine.NotYourCut(name) : _engine.NotYourButton(name);
            await bot.AnswerCallbackQuery(callback.Id, Toast(refusal));
            return;
        }

        if (command == "cut")
        {
            await OnCutCallback(callback, message, modeText == "yes");
            return;
        }

        if (!EnforcesCooldown(message.Chat) && !TryConsumeKeyboard(message.Chat.Id, message.Id))
        {
            await bot.AnswerCallbackQuery(callback.Id, Toast(catalog.Misc["keyboardUsedToast"]));
            return;
        }

        var mode = modeText switch
        {
            "risky" => MeasurementMode.Risky,
            "allin" => MeasurementMode.AllIn,
            _ => MeasurementMode.Calm,
        };

        var reply = await MeasureAsync(message.Chat, callback.From, mode, composeRefusal: false);
        if (reply.Cooldown)
        {
            // группы: даблклик или вчерашняя клавиатура — только тост, edit затёр бы
            // свежее сообщение с результатом замера текстом отказа
            // (в личке кулдауна нет — даблклик гасит кольцо отработавших клавиатур выше)
            await bot.AnswerCallbackQuery(callback.Id, Toast(catalog.Misc["cooldownToast"]));
            return;
        }

        await bot.AnswerCallbackQuery(callback.Id);
        await ReplaceKeyboardAsync(message, reply.Text!);

        foreach (var evt in await ComposeEventsAsync(message.Chat.Id, reply.KingBefore, callback.From.Id, reply.Outcome!))
            await bot.SendMessage(message.Chat, evt, messageThreadId: TopicOf(message));
    }

    private async Task ReplaceKeyboardAsync(Message message, string text)
    {
        try
        {
            await bot.EditMessageText(message.Chat, message.Id, text);
        }
        catch (ApiRequestException)
        {
            // Старое сообщение уже не отредактировать.
            await bot.SendMessage(message.Chat, text, messageThreadId: TopicOf(message));
        }
    }

    // ---------- общий сценарий замера ----------

    private sealed record MeasureReply(bool Cooldown, string? Text, KingSnapshot? KingBefore, MeasurementOutcome? Outcome);

    /// <summary>
    /// Ядро замера для кнопки и шортката: участник, король «до», Measure, сохранение, текст.
    /// События — отдельным шагом (<see cref="ComposeEventsAsync"/>) ПОСЛЕ показа результата:
    /// замер уже закоммичен, и сбой запроса короля не должен оставить игрока без текста.
    /// composeRefusal — шорткату на кулдауне нужна отказ-фраза, кнопке хватает тоста.
    /// </summary>
    private async Task<MeasureReply> MeasureAsync(Chat chat, User from, MeasurementMode mode, bool composeRefusal)
    {
        using var db = _createContext();
        var member = await db.FindMemberAsync(chat.Id, from.Id);
        if (member is null)
        {
            member = Member.Create(chat.Id, from.Id, DisplayNameOf(from), config, DateTime.UtcNow);
            db.Members.Add(member);
        }
        else
        {
            member.Rename(DisplayNameOf(from));
        }

        // короля фиксируем ДО замера: EF вернёт трекнутый экземпляр, мутации после — исказят срез
        var kingBefore = Snapshot(await db.KingOfChatAsync(chat.Id));

        var outcome = member.Measure(mode, config, Random.Shared, GameDay.Today(config),
            enforceCooldown: EnforcesCooldown(chat));
        if (outcome is MeasurementOutcome.Cooldown)
        {
            if (!composeRefusal)
                return new(Cooldown: true, null, null, null);
            var refusal = _engine.ComposeMeasurement(member, outcome);
            await db.SaveChangesAsync(); // кольцо анти-повтора
            return new(Cooldown: true, refusal, null, null);
        }

        var text = _engine.ComposeMeasurement(member, outcome);
        await db.SaveChangesAsync(); // состояние замера + кольца — одной транзакцией
        return new(Cooldown: false, text, kingBefore, outcome);
    }

    /// <summary>Король «после» — свежим контекстом: всё уже в БД, обработка последовательная.</summary>
    private async Task<List<string>> ComposeEventsAsync(long chatId, KingSnapshot? kingBefore, long userId, MeasurementOutcome outcome)
    {
        using var db = _createContext();
        var kingAfter = Snapshot(await db.KingOfChatAsync(chatId));
        return [.. ChatEventDetector.Detect(kingBefore, kingAfter, userId, outcome).Select(_engine.ComposeEvent)];
    }

    // ---------- /top ----------

    private async Task OnTop(Message msg)
    {
        using var db = _createContext();
        var top = await db.TopOfChatAsync(msg.Chat.Id, 10);
        if (top.Count == 0)
        {
            await bot.SendMessage(msg.Chat, catalog.Misc["topEmpty"], messageThreadId: TopicOf(msg));
            return;
        }

        var lines = new List<string> { catalog.Misc["topHeader"] };
        for (var i = 0; i < top.Count; i++)
        {
            var place = i switch { 0 => "🥇", 1 => "🥈", 2 => "🥉", _ => $"{i + 1}." };
            lines.Add($"{place} {top[i].DisplayName} — {catalog.Formatter.Format(top[i].LogLength)}");
        }
        await bot.SendMessage(msg.Chat, string.Join('\n', lines), messageThreadId: TopicOf(msg));
    }

    // ---------- Общее ----------

    /// <summary>Суточный лимит замера действует только в группах; личка — без кулдауна (диздок §1).</summary>
    private static bool EnforcesCooldown(Chat chat) => chat.Type is not ChatType.Private;

    /// <summary>Тема форум-группы: без явного messageThreadId ответ упал бы в General.
    /// Только настоящие топики — MessageThreadId есть и у комментариев к постам канала,
    /// но sendMessage с ним туда вернул бы «message thread not found».</summary>
    private static int? TopicOf(Message msg) => msg.IsTopicMessage ? msg.MessageThreadId : null;

    private static KingSnapshot? Snapshot(Member? king) =>
        king is null ? null : new KingSnapshot(king.UserId, king.DisplayName, king.LogLength);

    /// <summary>Текст answerCallbackQuery ограничен 200 символами (Bot API).</summary>
    private static string Toast(string text) => text.Length <= 200 ? text : text[..199] + "…";

    /// <summary>Имя для БД и сообщений; лимит колонки 128 — усечение здесь (architecture.md §3).</summary>
    private static string DisplayNameOf(User user)
    {
        var name = string.IsNullOrWhiteSpace(user.LastName) ? user.FirstName : $"{user.FirstName} {user.LastName}";
        if (name.Length > 128)
        {
            name = name[..128];
            if (char.IsHighSurrogate(name[^1]))
                name = name[..^1]; // не рассекаем эмодзи на границе усечения
        }
        return name;
    }
}
