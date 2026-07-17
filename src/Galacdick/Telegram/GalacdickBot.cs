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
/// Роутинг апдейтов: /grow (клавиатура режимов) /top /help + callback кнопок.
/// Обработка последовательная (event-based polling), контекст БД — на операцию.
/// </summary>
public sealed class GalacdickBot(TelegramBotClient bot, User me, GameConfig config, PhraseCatalog catalog)
{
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
            case "/top": await OnTop(msg); break;
            case "/help" or "/start": await bot.SendMessage(msg.Chat, _engine.Help()); break;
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
        using var db = BotDbContext.CreateProduction();
        var member = await db.FindMemberAsync(msg.Chat.Id, user.Id);

        if (member is not null && member.LastMeasuredOn is { } last && last >= GameDay.Today(config))
        {
            // кулдаун — отказ сразу, клавиатуру не показываем
            var refusal = _engine.ComposeMeasurement(member, new MeasurementOutcome.Cooldown(last));
            await db.SaveChangesAsync(); // кольцо анти-повтора
            await bot.SendMessage(msg.Chat, refusal);
            return;
        }

        var greeting = member is null ? catalog.Misc["firstMeasure"] + "\n\n" : "";
        await bot.SendMessage(msg.Chat, $"{greeting}{DisplayNameOf(user)}, выбирай режим замера:",
            replyMarkup: ModeKeyboard(user.Id));
    }

    private static InlineKeyboardMarkup ModeKeyboard(long userId) => new(new[]
    {
        new[] { InlineKeyboardButton.WithCallbackData("🍆 Спокойно замерить", $"grow:{userId}:calm") },
        new[] { InlineKeyboardButton.WithCallbackData("🎲 Рискнуть", $"grow:{userId}:risky") },
        new[] { InlineKeyboardButton.WithCallbackData("🚀 Всё или ничего", $"grow:{userId}:allin") },
    });

    // ---------- callback кнопки режима ----------

    private async Task OnCallback(CallbackQuery callback)
    {
        if (callback.Data?.Split(':') is not ["grow", var ownerIdText, var modeText]
            || !long.TryParse(ownerIdText, out var ownerId)
            || callback.Message is not { } message)
        {
            await bot.AnswerCallbackQuery(callback.Id);
            return;
        }

        if (callback.From.Id != ownerId)
        {
            // чужая кнопка: осадить тостом, клавиатуру не трогаем
            await bot.AnswerCallbackQuery(callback.Id, Toast(_engine.NotYourButton(DisplayNameOf(callback.From))));
            return;
        }

        var mode = modeText switch
        {
            "risky" => MeasurementMode.Risky,
            "allin" => MeasurementMode.AllIn,
            _ => MeasurementMode.Calm,
        };

        using var db = BotDbContext.CreateProduction();
        var chatId = message.Chat.Id;
        var member = await db.FindMemberAsync(chatId, callback.From.Id);
        if (member is null)
        {
            member = Member.Create(chatId, callback.From.Id, DisplayNameOf(callback.From), config, DateTime.UtcNow);
            db.Members.Add(member);
        }
        else
        {
            member.Rename(DisplayNameOf(callback.From));
        }

        // короля фиксируем ДО замера: EF вернёт трекнутый экземпляр, мутации после — исказят срез
        var kingBefore = Snapshot(await db.KingOfChatAsync(chatId));

        var outcome = member.Measure(mode, config, Random.Shared, GameDay.Today(config));
        if (outcome is MeasurementOutcome.Cooldown)
        {
            // даблклик или вчерашняя клавиатура: только тост — edit затёр бы
            // свежее сообщение с результатом замера текстом отказа
            await bot.AnswerCallbackQuery(callback.Id, Toast(catalog.Misc["cooldownToast"]));
            return;
        }

        await bot.AnswerCallbackQuery(callback.Id);
        var text = _engine.ComposeMeasurement(member, outcome);
        await db.SaveChangesAsync(); // состояние замера + кольца — одной транзакцией

        try
        {
            await bot.EditMessageText(message.Chat, message.Id, text);
        }
        catch (ApiRequestException)
        {
            await bot.SendMessage(message.Chat, text); // старую клавиатуру уже не отредактировать
        }

        var kingAfter = Snapshot(await db.KingOfChatAsync(chatId));
        foreach (var evt in ChatEventDetector.Detect(kingBefore, kingAfter, member.UserId, outcome))
            await bot.SendMessage(message.Chat, _engine.ComposeEvent(evt));
    }

    // ---------- /top ----------

    private async Task OnTop(Message msg)
    {
        using var db = BotDbContext.CreateProduction();
        var top = await db.TopOfChatAsync(msg.Chat.Id, 10);
        if (top.Count == 0)
        {
            await bot.SendMessage(msg.Chat, catalog.Misc["topEmpty"]);
            return;
        }

        var lines = new List<string> { catalog.Misc["topHeader"] };
        for (var i = 0; i < top.Count; i++)
        {
            var place = i switch { 0 => "🥇", 1 => "🥈", 2 => "🥉", _ => $"{i + 1}." };
            lines.Add($"{place} {top[i].DisplayName} — {catalog.Formatter.Format(top[i].LogLength)}");
        }
        await bot.SendMessage(msg.Chat, string.Join('\n', lines));
    }

    // ---------- Общее ----------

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
