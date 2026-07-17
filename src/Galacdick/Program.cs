using Galacdick.Data;
using Galacdick.Domain;
using Galacdick.Messaging;
using Microsoft.EntityFrameworkCore;

// Телеграм-обвязка появится на следующем этапе (.ai/design/architecture.md §2).
// Пока — смоук: конфиг загружается и валиден, движок отвечает, БД мигрирует.
var config = GameConfig.Load();

Console.WriteLine("galacdick: конфиг загружен и валиден.");
Console.WriteLine($"Старт: x = {config.StartLogLength} (10 см), стена: midpoint x = {config.HazardMidpoint}.");
Console.WriteLine();
Console.WriteLine("Хазард по реперным точкам (спокойный режим):");
foreach (var x in (double[])[-1, 10, 20, 24, 26, 26.94, 28, 29.5, 31, 33])
    Console.WriteLine($"  x = {x,6:F2}  →  p = {GrowthEngine.Hazard(x, config):P2}");

Console.WriteLine();
using var db = BotDbContext.CreateProduction();
db.Database.Migrate();
// WAL — свойство файла БД, но включаем на каждом старте: дёшево и переживает пересоздание файла.
db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
Console.WriteLine($"БД готова, участников: {db.Members.Count()}");

Console.WriteLine();
var catalog = PhraseCatalog.Load();
Console.WriteLine($"Фразы загружены и валидны: {catalog.Stats}.");

// Демо сборки сообщений на разных масштабах (сид фиксирован — вывод стабилен)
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
