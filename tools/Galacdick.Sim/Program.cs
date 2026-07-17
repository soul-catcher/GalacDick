using System.Diagnostics;
using System.Globalization;
using Galacdick.Domain;
using Galacdick.Sim;

// Монте-Карло тюнинг-симулятор (диздок §7, growth-algorithm.md §7–8): гоняет чистый
// GrowthEngine по четырём стратегиям и сверяет факты с acceptance-целями. Цели напечатаны
// как в каноне, статусы честные. Детерминизм: игрок i получает new Random(baseSeed + i).

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; // числа с точкой на любой машине

var baseSeed = args.Length > 0 ? int.Parse(args[0]) : 42;
var config = GameConfig.Load();
var report = new Report();

Console.WriteLine($"galacdick-sim: baseSeed = {baseSeed}; Вселенная x = {Simulator.UniverseLogLength} (log10 от 8.8e26 м).");

// ── Часть 1: «первый год» — свежие игроки бегут к Вселенной ──────────────────
report.Section($"Часть 1 — «первый год»: {Simulator.FirstYearPlayers} свежих игроков на стратегию, " +
               $"до касания Вселенной или {Simulator.FirstYearMaxDays} дней");

foreach (var strategy in (Strategy[])[Strategy.Calm, Strategy.Risky, Strategy.AllIn, Strategy.Smart])
{
    var r = Simulator.RunFirstYear(strategy, config, baseSeed);
    var name = strategy.Title();
    var (lo, hi) = strategy switch
    {
        Strategy.Calm => (450, 520),
        Strategy.Risky => (240, 330),
        Strategy.AllIn => (150, 210),
        Strategy.Smart => (180, 280),
        _ => throw new UnreachableException(),
    };

    report.Check($"Первое касание Вселенной ({name}), медиана", $"{lo}–{hi} дн",
        $"{FormatDay(r.TouchMedian)} дн", r.TouchMedian >= lo && r.TouchMedian <= hi);
    report.Info($"— p25 / p75 ({name})", $"{FormatDay(r.TouchP25)} / {FormatDay(r.TouchP75)} дн");
    if (r.TouchedShare < 1)
        report.Info($"— не дошли за {Simulator.FirstYearMaxDays} дн ({name})", $"{1 - r.TouchedShare:P2} игроков");

    if (strategy == Strategy.Calm)
    {
        // Цель диздока записана с шагом 0.1 см, поэтому сравниваем с допуском в полшага:
        // честный теоретический минимум 10·(10^0.053 − 1) ≈ 1.298 см в каноне округлён до 1.3.
        const double toleranceCm = 0.05;
        report.Check("Прибавка дня 1 (calm, рост без джекпота)", "1.3–2.6 см",
            $"мин {r.DayOneMinCm:F2} · сред {r.DayOneMeanCm:F2} · макс {r.DayOneMaxCm:F2} см",
            r.DayOneMinCm >= 1.3 - toleranceCm && r.DayOneMaxCm <= 2.6 + toleranceCm);
        report.Check("Отвалов за первые 365 дн (calm), сред. на игрока", "1.5–3",
            $"{r.FallsFirstYearMean:F2}", r.FallsFirstYearMean is >= 1.5 and <= 3);
    }
}

// ── Часть 2: «ветеран» — стационарный режим у стены ──────────────────────────
report.Section($"Часть 2 — «ветеран»: {Simulator.VeteranPlayers} игроков, {Simulator.VeteranDays} дней, " +
               $"метрики после burn-in {Simulator.VeteranBurnIn} дней");

foreach (var strategy in (Strategy[])[Strategy.Smart, Strategy.Calm])
{
    var v = Simulator.RunVeteran(strategy, config, baseSeed);
    var name = strategy.Title();

    if (strategy == Strategy.Smart)
    {
        // Цели диздока сформулированы для разумной игры — сверяем по smart.
        report.Check($"Медиана x ({name})", "23–25", $"{v.MedianX:F2}", v.MedianX is >= 23 and <= 25);
        report.Info($"— p10 / p90 x ({name})", $"{v.P10X:F2} / {v.P90X:F2}");
        report.Check($"Касаний Вселенной в год ({name})", "3–6", $"{v.TouchesPerYear:F2}",
            v.TouchesPerYear is >= 3 and <= 6);
        report.Check($"Доля дней с x > {config.BeyondUniverseThreshold:F0} ({name})", "1–4 %",
            $"{v.BeyondShare:P2}", v.BeyondShare is >= 0.01 and <= 0.04);
    }
    else
    {
        report.Info($"Медиана x ({name})", $"{v.MedianX:F2}");
        report.Info($"— p10 / p90 x ({name})", $"{v.P10X:F2} / {v.P90X:F2}");
        report.Info($"Касаний Вселенной в год ({name})", $"{v.TouchesPerYear:F2}");
        report.Info($"Доля дней с x > {config.BeyondUniverseThreshold:F0} ({name})", $"{v.BeyondShare:P2}");
    }

    // Откат с высоты от режима не зависит (диздок: режим влияет только на шанс), поэтому
    // цель §7 сверяем один раз — по smart; для calm та же метрика печатается справочно,
    // иначе итог задваивал бы одну цель.
    if (v.DropCount > 0)
    {
        report.Info($"Средний Drop с высоты x > {Simulator.HighFallThreshold:F0} ({name}), log10",
            $"{v.MeanDrop:F2} (отвалов: {v.DropCount})");
        if (strategy == Strategy.Smart)
            report.Check($"Откат с высоты ({name}), мес. прогресса", "1–2.5",
                $"{v.MeanDropMonths:F2}", v.MeanDropMonths is >= 1 and <= 2.5);
        else
            report.Info($"Откат с высоты ({name}), мес. прогресса", $"{v.MeanDropMonths:F2}");
    }
    else
    {
        report.Info($"Отвалы с высоты x > {Simulator.HighFallThreshold:F0} ({name})", "не случились");
    }
}

report.Print();

// День касания с учётом цензуры: +∞ — игрок не дошёл за лимит части 1.
static string FormatDay(double day) =>
    double.IsFinite(day) ? day.ToString("F0") : $">{Simulator.FirstYearMaxDays}";
