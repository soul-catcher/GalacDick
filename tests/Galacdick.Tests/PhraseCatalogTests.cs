using System.Text.Json;
using System.Text.Json.Nodes;
using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>
/// Загрузка и валидация боевых JSON-пулов (phrases-algorithm.md §3, §7): полнота пулов
/// и падение с понятной ошибкой на испорченной копии ресурсов.
/// </summary>
public class PhraseCatalogTests
{
    // ---------- Боевые ресурсы ----------

    [Fact]
    public void Load_RealResources_PassesValidationAndPoolsAreFull()
    {
        // Сам факт загрузки — прогон всей валидации на боевых ресурсах
        var catalog = PhraseCatalog.Load();

        // Целевые объёмы диздока §3; счётчики в сообщении — для диагностики
        Assert.True(catalog.Growth.Values.Sum(p => p.Count) >= 190, catalog.Stats);
        Assert.True(catalog.Falls.Values.Sum(p => p.Count) >= 180, catalog.Stats);
        Assert.True(catalog.ZeroedFalls.Count >= 8, catalog.Stats);
        Assert.True(catalog.Cooldown.Count >= 20, catalog.Stats);
        Assert.True(catalog.Events.Values.Sum(p => p.Count) >= 70, catalog.Stats);
        Assert.True(catalog.Comparisons.Count >= 120, catalog.Stats);
        Assert.True(catalog.Misc.ContainsKey("help"));
    }

    [Fact]
    public void Catalog_HasAtLeastFiveHundredDistinctJokes()
    {
        var catalog = PhraseCatalog.Load();
        var texts = catalog.Growth.Values.SelectMany(pool => pool)
            .Concat(catalog.Falls.Values.SelectMany(pool => pool))
            .Concat(catalog.ZeroedFalls)
            .Concat(catalog.Cuts.Values.SelectMany(pool => pool))
            .Concat(catalog.Cooldown)
            .Concat(catalog.Events.Values.SelectMany(pool => pool))
            .Select(p => p.Text.Trim()).ToList();

        Assert.Distinct(texts);
        Assert.True(texts.Count >= 500, catalog.Stats);
    }

    // ---------- Испорченные копии ----------

    [Fact]
    public void Load_UnknownPlaceholder_ThrowsWithPhraseId()
    {
        var dir = CopyResources();
        try
        {
            var id = "";
            CorruptGrowth(dir, phrases =>
            {
                var victim = phrases[0]!;
                id = victim["id"]!.GetValue<string>();
                victim["text"] = victim["text"]!.GetValue<string>() + " {oops}";
            });

            var ex = Assert.Throws<InvalidDataException>(() => PhraseCatalog.Load(dir));
            Assert.Contains("{oops}", ex.Message);
            Assert.Contains(id, ex.Message); // ошибка называет виновную фразу
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_EmptyGrowthBucket_Throws()
    {
        var dir = CopyResources();
        try
        {
            CorruptGrowth(dir, phrases =>
            {
                foreach (var omega in phrases
                             .Where(p => p!["bucket"]!.GetValue<string>() == "omega").ToList())
                    phrases.Remove(omega);
            });

            var ex = Assert.Throws<InvalidDataException>(() => PhraseCatalog.Load(dir));
            Assert.Contains("пуст бакет", ex.Message);
            Assert.Contains("Omega", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_DuplicateId_Throws()
    {
        var dir = CopyResources();
        try
        {
            CorruptGrowth(dir, phrases => phrases.Add(phrases[0]!.DeepClone()));

            var ex = Assert.Throws<InvalidDataException>(() => PhraseCatalog.Load(dir));
            Assert.Contains("дубль id", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---------- Хелперы порчи ----------

    /// <summary>Копия боевых ресурсов во временной папке — портим её, не трогая оригинал.</summary>
    private static string CopyResources()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Resources");
        var temp = Directory.CreateTempSubdirectory("galacdick-resources-").FullName;
        foreach (var file in Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories))
        {
            var target = Path.Combine(temp, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return temp;
    }

    private static void CorruptGrowth(string resourcesDir, Action<JsonArray> corrupt)
    {
        var path = Path.Combine(resourcesDir, "phrases", "growth.json");
        var docOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        var root = JsonNode.Parse(File.ReadAllText(path), documentOptions: docOptions)!;
        corrupt(root["phrases"]!.AsArray());
        File.WriteAllText(path, root.ToJsonString());
    }
}
