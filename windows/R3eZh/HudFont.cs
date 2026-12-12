using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace R3eZh;

internal static class HudFont
{
    internal static byte[] Create(IEnumerable<KeyValuePair<string, JsonObject>> panels, string alphabet,
        string folder, bool includeDriverNames)
    {
        var types = new[] { "Microsoft YaHei", "DengXian", "SimHei", "SimSun" };
        var required = alphabet.EnumerateRunes().Select(rune => rune.Value).ToHashSet();
        var errors = new List<string>();
        foreach (var family in types)
        foreach (var weight in new[] { FontWeights.Bold, FontWeights.Normal }.Distinct())
        {
            try
            {
                var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, weight, FontStretches.Normal);
                if (!typeface.TryGetGlyphTypeface(out var source) || !source.FamilyNames.Values.Any(name =>
                    name.Equals(family, StringComparison.OrdinalIgnoreCase))) continue;
                if (source.EmbeddingRights is not (FontEmbeddingRight.Installable or FontEmbeddingRight.PreviewAndPrint or
                    FontEmbeddingRight.Editable)) continue;
                var cmap = source.CharacterToGlyphMap;
                if (!required.All(cmap.ContainsKey)) continue;
                // Names are supplied at runtime. Retain the available CJK characters only on those panels.
                var keep = cmap.Where(item => required.Contains(item.Key) || item.Key is >= 0xA0 and <= 0x52F ||
                    item.Key is >= 0x1E00 and <= 0x20CF || includeDriverNames && IsNameCharacter(item.Key))
                    .Select(item => item.Value).Distinct().ToArray();
                var bytes = source.ComputeSubset(keep);
                if (bytes.Length < 4 || !bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 1, 0, 0 }))
                    continue;
                // WPF caches a directory's font collection on first use. A later file in that
                // directory can be invisible to GlyphTypeface, even with a unique filename.
                var directory = Directory.CreateDirectory(Path.Combine(folder, $"font-{Guid.NewGuid():N}"));
                var path = Path.Combine(directory.FullName, HudLocalization.FontName + ".ttf");
                File.WriteAllBytes(path, bytes);
                var subset = new GlyphTypeface(new Uri(path));
                bool Present(int code) => subset.CharacterToGlyphMap.TryGetValue(code, out var glyph) && glyph != 0;
                if (!required.All(Present) || includeDriverNames &&
                    cmap.Any(item => item.Value != 0 && IsNameCharacter(item.Key) && !Present(item.Key)))
                    throw new InvalidDataException("生成的 HUD 字体子集缺少字符。");
                VerifyWidths(panels, subset);
                return bytes;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                errors.Add($"{family}：{ex.Message}");
            }
        }
        throw new InvalidDataException($"无法从 Windows 简体中文字体生成 HUD 字形。{string.Join("；", errors.Distinct())}");
    }

    private static bool IsNameCharacter(int codePoint) => codePoint is
        >= 0x3000 and <= 0x30FF or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or
        >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFEF;

    private static void VerifyWidths(IEnumerable<KeyValuePair<string, JsonObject>> panels, GlyphTypeface font)
    {
        foreach (var (name, panel) in panels)
        foreach (var element in panel["elements"]!.AsArray())
        {
            if (element?["fontFamily"]?.GetValue<string>() != HudLocalization.FontName || element["value"] is not JsonValue value ||
                !value.TryGetValue<string>(out var text) || element["width"] is not JsonValue width ||
                !width.TryGetValue<double>(out var availableWidth))
                continue;
            if (element["fontSize"] is not JsonValue size || !size.TryGetValue<double>(out var fontSize) || fontSize <= 0)
                throw new InvalidDataException($"{name} 的 HUD 字号无效。");
            var widthUsed = text.ReplaceLineEndings("\n").Split('\n').Max(line =>
                line.EnumerateRunes().Sum(rune => font.AdvanceWidths[font.CharacterToGlyphMap[rune.Value]])) * fontSize;
            if (widthUsed > availableWidth)
                throw new InvalidDataException($"{name} 的 {element["id"]} 中文超出原有宽度。");
        }
    }
}
