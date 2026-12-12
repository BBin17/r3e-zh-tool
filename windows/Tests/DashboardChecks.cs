using System.Text.Json.Nodes;

namespace R3eZh;

internal static class DashboardChecks
{
    internal static void Run(Dictionary<string, string> panels)
    {
        var recipe = JsonNode.Parse(Assets.Read("DashboardTranslations.json"))!.AsObject();
        var count = 0;
        var labels = 0;
        foreach (var (name, path) in panels.Where(p => DashboardLocalization.IsKnown(p.Key)))
        {
            var data = new FileInfo(path).Directory!.Parent!.Parent!.Parent!;
            var backup = Path.Combine(data.FullName, "General", "zh-hud-backups", name + ".json");
            var original = File.ReadAllBytes(File.Exists(backup) ? backup : path);
            var bytes = File.ReadAllBytes(path);
            if (!DashboardLocalization.Supports(name, original))
            {
                if (File.Exists(backup)) throw new InvalidDataException("Unknown dashboard changed " + name);
                continue;
            }
            if (DashboardLocalization.Supports(name, bytes) || !File.Exists(backup))
                throw new InvalidDataException("Supported dashboard skipped " + name);
            try
            {
                DashboardLocalization.Translate(name, bytes);
                throw new Exception("Already modified dashboard accepted " + name);
            }
            catch (InvalidDataException) { }
            var before = DashboardLocalization.Parse(original);
            var after = DashboardLocalization.Parse(bytes);
            var model = recipe[name]!;
            if (!after["fonts"]!.AsObject().Remove(HudLocalization.FontName))
                throw new InvalidDataException("No font " + name);
            var byId = before["elements"]!.AsArray().Where(e => e?["type"]?.GetValue<string>() == "text")
                .ToDictionary(e => e!["id"]!.GetValue<string>(), e => e!);
            var fields = 0;
            foreach (var text in after["elements"]!.AsArray().OfType<JsonObject>())
            {
                if (text["fontFamily"]?.GetValue<string>() != HudLocalization.FontName) continue;
                var id = text["id"]!.GetValue<string>();
                var old = byId[id];
                void Verify(JsonNode? actual, JsonNode? expected)
                {
                    if (expected is null || !JsonNode.DeepEquals(actual, expected))
                        throw new InvalidDataException($"Wrong translation {name} {id}");
                    labels++;
                }
                if (model["labels"]![id] is { } label)
                {
                    Verify(text["value"], label);
                    if (old["value"]!.GetValue<string>().Count(c => c == '\n') !=
                        label.GetValue<string>().Count(c => c == '\n'))
                        throw new InvalidDataException($"Dashboard line count {name} {id}");
                    text["value"] = old["value"]!.DeepClone();
                }
                else if (model["prefixes"]![id] is { } prefix)
                {
                    Verify(text["format"]!["prefix"], prefix);
                    text["format"]!["prefix"] = old["format"]!["prefix"]!.DeepClone();
                }
                else
                {
                    for (int i = 1; i <= 2; i++)
                    {
                        Verify(text["value"]!["args"]![i], model["warnings"]![id]![i-1]);
                        text["value"]!["args"]![i] = old["value"]!["args"]![i]!.DeepClone();
                    }
                }
                var ratio = text["fontSize"]!.GetValue<double>() / old["fontSize"]!.GetValue<double>();
                if (ratio is < .68 or > 1) throw new InvalidDataException($"Dashboard text size {name} {id}");
                text["fontSize"] = old["fontSize"]!.DeepClone();
                text["fontFamily"] = old["fontFamily"]!.DeepClone();
                fields++;
            }
            if (fields != new[] { "labels", "prefixes", "warnings" }.Sum(k => model[k]!.AsObject().Count)
                || !JsonNode.DeepEquals(before, after))
                throw new InvalidDataException("Unexpected dashboard change " + name);
            count++;
        }
        Console.WriteLine($"PASS {count} dashboards, {labels} labels, live signals, units and layout preserved");
    }
}
