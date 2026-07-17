using Galacdick.Data;
using Galacdick.Domain;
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
