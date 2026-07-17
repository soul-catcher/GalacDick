namespace Galacdick.Sim;

/// <summary>
/// Копилка строк отчёта и печать читаемой таблицы «метрика | цель | факт | статус».
/// Статусы: OK / MISS — сверка с целью из диздока §7, «инфо» — метрика без цели.
/// </summary>
public sealed class Report
{
    private abstract record Item;

    private sealed record Header(string Title) : Item;

    private sealed record Row(string Metric, string Target, string Fact, string Status) : Item;

    private readonly List<Item> _items = [];

    public void Section(string title) => _items.Add(new Header(title));

    /// <summary>Метрика с целью: честная сверка, никакой подгонки факта.</summary>
    public void Check(string metric, string target, string fact, bool ok) =>
        _items.Add(new Row(metric, target, fact, ok ? "OK" : "MISS"));

    /// <summary>Метрика без цели — печатается со статусом «инфо».</summary>
    public void Info(string metric, string fact) =>
        _items.Add(new Row(metric, "—", fact, "инфо"));

    public void Print()
    {
        var rows = _items.OfType<Row>().ToList();
        var w1 = Math.Max("Метрика".Length, rows.Max(r => r.Metric.Length));
        var w2 = Math.Max("Цель".Length, rows.Max(r => r.Target.Length));
        var w3 = Math.Max("Факт".Length, rows.Max(r => r.Fact.Length));
        var w4 = Math.Max("Статус".Length, rows.Max(r => r.Status.Length));
        var divider = new string('─', w1 + w2 + w3 + w4 + 9);

        foreach (var item in _items)
        {
            switch (item)
            {
                case Header header:
                    Console.WriteLine();
                    Console.WriteLine(header.Title);
                    Console.WriteLine(divider);
                    Console.WriteLine(Line("Метрика", "Цель", "Факт", "Статус"));
                    Console.WriteLine(divider);
                    break;
                case Row row:
                    Console.WriteLine(Line(row.Metric, row.Target, row.Fact, row.Status));
                    break;
            }
        }

        var checks = rows.Count(r => r.Status is "OK" or "MISS");
        var misses = rows.Count(r => r.Status == "MISS");
        Console.WriteLine();
        Console.WriteLine(misses == 0
            ? $"Итог: все {checks} целей диздока в норме."
            : $"Итог: {misses} из {checks} целей диздока мимо (MISS).");

        string Line(string metric, string target, string fact, string status) =>
            $"{metric.PadRight(w1)} | {target.PadRight(w2)} | {fact.PadRight(w3)} | {status}";
    }
}
