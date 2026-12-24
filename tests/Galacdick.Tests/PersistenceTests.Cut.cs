using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Galacdick.Data;
using Galacdick.Domain;
using Galacdick.Messaging;
using Galacdick.Telegram;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Galacdick.Tests;

public sealed partial class PersistenceTests
{
    private static readonly User Owner = new() { Id = 42, FirstName = "Вася" };
    private static readonly User Other = new() { Id = 17, FirstName = "Петя" };
    private static readonly Chat Group = new() { Id = -1001, Type = ChatType.Supergroup };

    // Настоящие обработчики и PostgreSQL. HTTP-запросы бота остаются внутри теста.
    private sealed class BotApi : HttpMessageHandler
    {
        public List<(string Method, JsonNode Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var method = request.RequestUri!.Segments[^1];
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
            Calls.Add((method, body));
            object result = method switch
            {
                "answerCallbackQuery" => true,
                "sendMessage" or "editMessageText" => new
                {
                    message_id = Calls.Count, date = 1, chat = new { id = Group.Id, type = "supergroup" },
                },
                _ => throw new InvalidOperationException(method),
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { ok = true, result }) };
        }
    }

    private GalacdickBot Handler(HttpClient client) => new(
        new TelegramBotClient("123456789:TEST_TOKEN", client),
        new User { Id = 1, FirstName = "Бот", Username = "test_bot", IsBot = true },
        Config, PhraseCatalog.Load(), CreateContext);

    private static Message Command() => new()
    {
        Chat = Group, From = Owner, Text = "/cut@test_bot", IsTopicMessage = true, MessageThreadId = 99,
    };

    private static Update Tap(int messageId, User user, string data) => new()
    {
        CallbackQuery = new CallbackQuery
        {
            Id = "123", From = user, ChatInstance = "test", Data = data,
            Message = new Message { Id = messageId, Chat = Group, MessageThreadId = 99, IsTopicMessage = true },
        }
    };

    [Fact]
    public async Task Cut_OnlyOwnerCanConfirmOnce_InTheOriginalChat()
    {
        using (var db = CreateMigratedContext())
        {
            db.Members.AddRange(MemberWithLength(Group.Id, Owner.Id, "Вася", 3),
                MemberWithLength(Group.Id, Other.Id, "Петя", 2),
                MemberWithLength(-1002, Owner.Id, "Вася", 4));
            await db.SaveChangesAsync();
        }

        var api = new BotApi();
        using var client = new HttpClient(api);
        var bot = Handler(client);
        await bot.OnMessage(Command(), UpdateType.Message);
        var prompt = Assert.Single(api.Calls).Body;
        Assert.Equal(99, prompt["message_thread_id"]!.GetValue<int>());
        Assert.Contains("Вася", prompt["text"]!.GetValue<string>());
        Assert.Contains("1 км", prompt["text"]!.GetValue<string>());
        Assert.Contains("10 см", prompt["text"]!.GetValue<string>());
        var yes = prompt["reply_markup"]!["inline_keyboard"]![0]![0]!["callback_data"]!.GetValue<string>();

        await bot.OnUpdate(Tap(1, Other, yes));
        Assert.Equal("answerCallbackQuery", api.Calls[^1].Method);
        Assert.NotEmpty(api.Calls[^1].Body["text"]!.GetValue<string>());
        using (var db = CreateContext())
            Assert.Equal(3, (await db.FindMemberAsync(Group.Id, Owner.Id))!.LogLength, 8);

        await bot.OnUpdate(Tap(1, Owner, yes));
        var edit = Assert.Single(api.Calls, c => c.Method == "editMessageText");
        Assert.Contains("→ 10 см", edit.Body["text"]!.GetValue<string>());
        Assert.Equal("sendMessage", api.Calls[^1].Method);
        Assert.Contains("Петя", api.Calls[^1].Body["text"]!.GetValue<string>());
        Assert.Equal(99, api.Calls[^1].Body["message_thread_id"]!.GetValue<int>());

        await bot.OnUpdate(Tap(1, Owner, yes));
        Assert.Single(api.Calls, c => c.Method == "editMessageText");
        using var read = CreateContext();
        var owner = (await read.FindMemberAsync(Group.Id, Owner.Id))!;
        Assert.Equal(Config.StartLogLength, owner.LogLength);
        Assert.Equal(3, owner.MaxLogLength, 8);
        Assert.Equal(Day1, owner.LastMeasuredOn);
        Assert.Single(owner.RecentPhraseIds);
        Assert.Equal(2, (await read.FindMemberAsync(Group.Id, Other.Id))!.LogLength, 8);
        Assert.Equal(4, (await read.FindMemberAsync(-1002, Owner.Id))!.LogLength, 8);
    }

    [Fact]
    public async Task Cut_RequiresAPreviousGainBeforeOfferingTheButtons()
    {
        using var db = CreateMigratedContext();
        var api = new BotApi();
        using var client = new HttpClient(api);
        var bot = Handler(client);

        await bot.OnMessage(Command(), UpdateType.Message);
        Assert.Empty(db.Members);

        db.Members.Add(Member.Create(Group.Id, Owner.Id, "Вася", Config, NowUtc));
        await db.SaveChangesAsync();
        await bot.OnMessage(Command(), UpdateType.Message);

        Assert.Equal(2, api.Calls.Count);
        Assert.All(api.Calls, call =>
        {
            Assert.Null(call.Body["reply_markup"]);
            Assert.Contains("/grow", call.Body["text"]!.GetValue<string>());
        });
    }

    [Fact]
    public async Task Cut_NoLongerAppliesAfterAnotherMeasurement()
    {
        using var db = CreateMigratedContext();
        var player = MemberWithLength(Group.Id, Owner.Id, "Вася", 3);
        db.Members.Add(player);
        await db.SaveChangesAsync();

        var api = new BotApi();
        using var client = new HttpClient(api);
        var bot = Handler(client);
        await bot.OnMessage(Command(), UpdateType.Message);
        var yes = api.Calls[0].Body["reply_markup"]!["inline_keyboard"]![0]![0]!["callback_data"]!.GetValue<string>();
        player.Measure(MeasurementMode.Calm, Config, new FakeRandom(Rolls.GrowthBy(Config, 1)), Day1.AddDays(1));
        await db.SaveChangesAsync();
        await bot.OnUpdate(Tap(1, Owner, yes));

        var edit = Assert.Single(api.Calls, c => c.Method == "editMessageText");
        Assert.Equal(PhraseCatalog.Load().Misc["cutChanged"], edit.Body["text"]!.GetValue<string>());
        using var read = CreateContext();
        Assert.Equal(player.LogLength, (await read.FindMemberAsync(Group.Id, Owner.Id))!.LogLength);
    }

    [Fact]
    public async Task Cut_CancelAlsoInvalidatesPreviousPrompt()
    {
        using (var db = CreateMigratedContext())
        {
            db.Members.Add(MemberWithLength(Group.Id, Owner.Id, "Вася", 3));
            await db.SaveChangesAsync();
        }

        var api = new BotApi();
        using var client = new HttpClient(api);
        var bot = Handler(client);
        await bot.OnMessage(Command(), UpdateType.Message);
        await bot.OnMessage(Command(), UpdateType.Message);
        var buttons = api.Calls[^1].Body["reply_markup"]!["inline_keyboard"]!;
        var yes = buttons[0]![0]!["callback_data"]!.GetValue<string>();
        var no = buttons[1]![0]!["callback_data"]!.GetValue<string>();

        await bot.OnUpdate(Tap(1, Owner, yes));
        await bot.OnUpdate(Tap(2, Owner, no));
        await bot.OnUpdate(Tap(2, Owner, yes));

        var edit = Assert.Single(api.Calls, c => c.Method == "editMessageText");
        Assert.Contains("отменено", edit.Body["text"]!.GetValue<string>());
        using var read = CreateContext();
        var owner = (await read.FindMemberAsync(Group.Id, Owner.Id))!;
        Assert.Equal(3, owner.LogLength, 8);
        Assert.Empty(owner.RecentPhraseIds);
    }
}
