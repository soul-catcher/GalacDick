using Galacdick.Data;
using Galacdick.Domain;
using Galacdick.Messaging;
using Galacdick.Telegram;
using Microsoft.EntityFrameworkCore;
using Telegram.Bot;

// Ручная композиция без DI и Generic Host (architecture.md §1)
var config = GameConfig.Load();
var catalog = PhraseCatalog.Load();
Console.WriteLine($"galacdick: конфиг валиден; {catalog.Stats}.");

using (var db = BotDbContext.CreateProduction())
{
    db.Database.Migrate();
    Console.WriteLine($"БД готова, участников: {db.Members.Count()}");
}

var token = Environment.GetEnvironmentVariable("GALACDICK_BOT_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    Console.WriteLine();
    Console.WriteLine("GALACDICK_BOT_TOKEN не задан — боевой запуск невозможен.");
    Console.WriteLine("Получи токен у @BotFather (см. docs/architecture.md §5) и задай переменную окружения.");
    Console.WriteLine("Пока — демо слоя сообщений:");
    ShowDemo(config, catalog);
    return;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var bot = new TelegramBotClient(token, cancellationToken: cts.Token);
var me = await bot.GetMe();
await bot.DeleteWebhook(); // страховка от 409, если токен когда-либо жил на вебхуке
await bot.SetMyCommands(
[
    ("/grow", "замерить: клавиатура режимов"),
    ("/grow_safe", "🍆 спокойно замерить"),
    ("/grow_risk", "🎲 рискнуть: рост ×2, риск ×2.2"),
    ("/grow_allin", "🚀 всё или ничего: рост ×3.5, риск ×4.5"),
    ("/cut", "✂️ отрезать себе до стартовой длины с подтверждением"),
    ("/top", "рейтинг чата по текущей длине"),
    ("/help", "как это устроено"),
]); // меню команд: при наборе /grow Телеграм подскажет и шорткаты
var handler = new GalacdickBot(bot, me, config, catalog);
bot.OnError += handler.OnError;
bot.OnMessage += handler.OnMessage;
bot.OnUpdate += handler.OnUpdate;

Console.WriteLine($"@{me.Username} запущен (long polling). Ctrl+C — остановка.");
try
{
    await Task.Delay(Timeout.Infinite, cts.Token);
}
catch (OperationCanceledException)
{
}
Console.WriteLine("Остановлен.");

static void ShowDemo(GameConfig config, PhraseCatalog catalog)
{
    Console.WriteLine();
    Console.WriteLine("Хазард по реперным точкам (спокойный режим):");
    foreach (var x in (double[])[-1, 10, 20, 24, 26, 26.94, 28, 29.5, 31, 33])
        Console.WriteLine($"  x = {x,6:F2}  →  p = {GrowthEngine.Hazard(x, config):P2}");

    Console.WriteLine();
    var engine = new PhraseEngine(catalog, new Random(7));
    var demo = Member.Create(0, 0, "Космонавт", config, DateTime.UtcNow);
    foreach (var x in (double[])[-0.95, 1.2, 5.0, 9.0, 15.0, 20.0, 25.0, 29.0])
    {
        var grown = new MeasurementOutcome.Grown(new MeasurementResult.Growth(x, x + 0.08, false), false, false);
        Console.WriteLine($"— {engine.ComposeMeasurement(demo, grown).ReplaceLineEndings(" ⏎ ")}");
    }
    var fallen = new MeasurementOutcome.Fallen(new MeasurementResult.Fall(20.0, 16.5, 3.5, FallSeverity.Heavy));
    Console.WriteLine($"— {engine.ComposeMeasurement(demo, fallen).ReplaceLineEndings(" ⏎ ")}");
    Console.WriteLine($"— {engine.ComposeEvent(new ChatEvent.KingOverthrown("Старый", "Новый", 24.2))}");
}
