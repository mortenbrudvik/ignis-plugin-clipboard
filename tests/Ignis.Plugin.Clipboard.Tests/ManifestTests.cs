using Shouldly;
using System.Text.Json;

namespace Ignis.Plugin.Clipboard.Tests;

public class ManifestTests
{
    [Fact]
    public void ThePluginJson_IsTheDesignsManifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindPluginJson()));
        var root = doc.RootElement;

        root.GetProperty("id").GetString().ShouldBe("ignis.clipboard");
        root.GetProperty("name").GetString().ShouldBe("Clipboard History");
        root.GetProperty("keyword").GetString().ShouldBe("cb");
        root.GetProperty("startup").GetString().ShouldBe("eager");
        root.GetProperty("protocolVersion").GetInt32().ShouldBe(1);
        root.GetProperty("minIgnisVersion").GetString().ShouldBe("2.2.0");
        root.GetProperty("version").GetString().ShouldBe("1.0.2");
        root.GetProperty("author").GetString().ShouldBe("Morten Brudvik");
        root.GetProperty("description").GetString().ShouldBe(
            "Search and paste text you copied. Keeps your last items encrypted on this PC; skips what password managers mark as private. Type 'cb'.");
        root.GetProperty("permissions").EnumerateArray().Select(p => p.GetString())
            .ShouldBe(["clipboard", "paste"]);

        root.TryGetProperty("items", out _).ShouldBeFalse();

        var settings = root.GetProperty("settings").EnumerateArray().ToList();
        settings.Count.ShouldBe(2);
        settings.Any(s => s.GetProperty("type").GetString() == "button").ShouldBeFalse();

        AssertNumber(settings[0], "maxItems", "Items to keep", 10, 1000, 200);
        AssertNumber(settings[1], "maxAgeDays", "Forget items after (days)", 1, 365, 30);
    }

    static void AssertNumber(JsonElement s, string key, string label, int min, int max, int def)
    {
        s.GetProperty("key").GetString().ShouldBe(key);
        s.GetProperty("type").GetString().ShouldBe("number");
        s.GetProperty("label").GetString().ShouldBe(label);
        s.GetProperty("min").GetInt32().ShouldBe(min);
        s.GetProperty("max").GetInt32().ShouldBe(max);
        s.GetProperty("default").GetInt32().ShouldBe(def);
    }

    static string FindPluginJson()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "plugin.json");
            if (File.Exists(candidate) && File.Exists(Path.Combine(dir.FullName, "Ignis.Plugin.Clipboard.csproj")))
                return candidate;
        }
        throw new FileNotFoundException("plugin.json of the repository");
    }
}
