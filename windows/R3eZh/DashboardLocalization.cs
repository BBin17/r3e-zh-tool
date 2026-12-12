using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3eZh;

// The same short label may denote different signals, even within one car.
// Only apply the element IDs to the exact original manifest they were reviewed against.
internal static class DashboardLocalization
{
    private sealed record Display(string Sha256, Dictionary<string, string> Labels,
        Dictionary<string, string> Prefixes, Dictionary<string, string[]> Warnings);

    private static readonly Dictionary<string, Display> Displays =
        JsonSerializer.Deserialize<Dictionary<string, Display>>(Assets.Read("DashboardTranslations.json"),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;

    internal static IEnumerable<string> Names => Displays.Keys;
    internal static bool IsKnown(string name) => Displays.ContainsKey(name);
    internal static bool Supports(string name, byte[] bytes) =>
        Displays.TryGetValue(name, out var display) && display.Sha256 == FileOps.Hash(bytes);
    internal static string Alphabet { get; } = string.Concat(Displays.Values
        .SelectMany(d => d.Labels.Values.Concat(d.Prefixes.Values).Concat(d.Warnings.Values.SelectMany(x => x)))
        .SelectMany(s => s).Where(c => c is not ('\n' or '\r')).Distinct());

    // The original Cayman GT4 CS display contains a 70-level signal expression.
    internal const int MaxDepth = 96;
    internal static JsonNode Parse(byte[] bytes) =>
        JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { MaxDepth = MaxDepth })!;

    internal static JsonObject Translate(string name, byte[] bytes)
    {
        if (!Supports(name, bytes) || Parse(bytes) is not JsonObject panel ||
            panel["fonts"] is not JsonObject fonts || fonts.ContainsKey(HudLocalization.FontName) ||
            panel["elements"] is not JsonArray elements)
            throw new InvalidDataException($"{name} 的仪表原版不兼容。");
        var display = Displays[name];
        var changed = 0;
        foreach (var item in elements)
        {
            if (item is not JsonObject element || element["type"]?.GetValue<string>() != "text" ||
                element["id"]?.GetValue<string>() is not { } id) continue;
            if (display.Labels.TryGetValue(id, out var label) && element["value"] is JsonValue original &&
                original.TryGetValue<string>(out _))
            {
                element["value"] = label;
                FitLabel(element, label);
            }
            else if (display.Prefixes.TryGetValue(id, out var prefix) &&
                     element["format"] is JsonObject format && format["prefix"] is JsonValue &&
                     element["fit"]?.GetValue<string>() == "shrink")
            {
                // Preserve the live reading, precision, unit suffix and built-in auto sizing.
                format["prefix"] = prefix;
            }
            else if (display.Warnings.TryGetValue(id, out var pair) && pair.Length == 2 &&
                     element["value"] is JsonObject value && value["op"]?.GetValue<string>() == "if" &&
                     value["args"] is JsonArray { Count: 3 } args && args[1] is JsonValue && args[2] is JsonValue)
            {
                args[1] = pair[0];
                args[2] = pair[1];
                FitLabel(element, pair[0]);
                FitLabel(element, pair[1]);
            }
            else continue;
            element["fontFamily"] = HudLocalization.FontName;
            changed++;
        }
        if (changed != display.Labels.Count + display.Prefixes.Count + display.Warnings.Count)
            throw new InvalidDataException($"{name} 的仪表翻译与控件不匹配。");
        fonts[HudLocalization.FontName] = new JsonObject();
        return panel;
    }

    private static void FitLabel(JsonObject element, string label)
    {
        var lines = label.Split('\n');
        var size = element["fontSize"]!.GetValue<double>();
        var limit = Math.Min(element["width"]!.GetValue<double>() * .98 / lines.Max(line => line.Length),
            element["height"]!.GetValue<double>() / (1.10 * lines.Length));
        if (size > limit) element["fontSize"] = Math.Floor(limit * 10) / 10;
    }
}
