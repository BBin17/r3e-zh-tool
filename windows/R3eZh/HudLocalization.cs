using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace R3eZh;

internal sealed class HudLocalization
{
    private const string FontName = "r3eracezh";
    private const string ReceiptName = "receipt.json";
    private const int Version = 7;
    private const int TranslationRevision = 6;
    private static readonly Regex Digest = new(@"\A[0-9a-f]{64}\z");
    private static readonly Lazy<JsonObject> Definitions =
        new(() => JsonNode.Parse(Assets.Read("HudTranslations.json"))!.AsObject());
    private static JsonObject Recipe => Definitions.Value;
    private static JsonObject Panels => Recipe["panels"]!.AsObject();
    private static IEnumerable<string> Names => Panels.Select(pair => pair.Key);

    private readonly string hud;
    private readonly string backups;
    private readonly string gameFiles;

    internal HudLocalization(string game)
    {
        gameFiles = Path.Combine(game, "Game");
        var data = Path.Combine(gameFiles, "GameData");
        hud = FileOps.Direct(Path.Combine(data, "Cosmo", "hud"));
        backups = FileOps.Direct(Path.Combine(data, "General", "zh-hud-backups"));
        if (!Directory.Exists(hud) || !Directory.Exists(Path.GetDirectoryName(backups)))
            throw new DirectoryNotFoundException("未找到游戏的 HUD 或 General 文件夹。");
    }

    private sealed record PanelHash(string Original, string Localized);
    private sealed record Receipt(string Hud, int Version, int Revision, string Font, Dictionary<string, PanelHash> Panels);

    private string Panel(string name) => Path.Combine(Path.GetDirectoryName(hud)!, name switch
    {
        "message_box" => "message_box",
        "connection_error" => "error",
        "replay_progress" => "replay",
        _ => "hud"
    }, name);
    private string Manifest(string name) => FileOps.Direct(Path.Combine(Panel(name), "manifest.json"));
    private string Font(string name) => FileOps.Direct(Path.Combine(Panel(name), "fonts", FontName + ".ttf"));
    private static string Original(string folder, string name) => FileOps.Direct(Path.Combine(folder, name + ".json"));

    private Mutex Lock()
    {
        var mutexName = @"Local\RaceRoomZhHud-" + FileOps.Hash(Encoding.UTF8.GetBytes(backups.ToLowerInvariant()));
        var mutex = new Mutex(true, mutexName, out var created);
        if (created) return mutex;
        mutex.Dispose();
        throw new InvalidOperationException("正在进行另一项 HUD 操作，请稍后重试。");
    }

    // A receipt must match the catalog of its own version, including on upgrade.
    private static readonly string[] LegacyPanels = ["timing_panel", "pit_limiter", "status_strip",
        "mfd", "standings", "message_log", "message_box", "start_procedure"];
    private static HashSet<string> Expected(int version) => version == Version ? Names.ToHashSet() :
        LegacyPanels.Take(version switch
        {
            1 => 3, 2 => 5, 3 or 4 => 6, 5 => 7, 6 => 8,
            _ => throw new InvalidDataException("此 HUD 备份需要兼容的汉化工具版本。")
        }).ToHashSet();

    private Receipt ReadReceipt()
    {
        var path = FileOps.Direct(Path.Combine(backups, ReceiptName));
        var json = JsonNode.Parse(File.ReadAllBytes(path))?.AsObject() ??
            throw new InvalidDataException("HUD 备份记录无法读取。");
        var receiptHud = json["hud"]?.GetValue<string>();
        if (!string.Equals(receiptHud, hud, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("HUD 备份与所选游戏目录不匹配。");
        var version = json["hud_version"]?.GetValue<int>() ?? 1;
        var font = json["font"]?.GetValue<string>() ?? "";
        var panelNode = json["panels"]?.AsObject() ?? throw new InvalidDataException("HUD 备份缺少面板记录。");
        if (!Expected(version).SetEquals(panelNode.Select(entry => entry.Key)) || !Digest.IsMatch(font))
            throw new InvalidDataException("HUD 备份面板或字体校验记录无效。");
        var panels = new Dictionary<string, PanelHash>();
        foreach (var (name, value) in panelNode)
        {
            var original = value?["original"]?.GetValue<string>() ?? "";
            var localized = value?["localized"]?.GetValue<string>() ?? "";
            if (!Digest.IsMatch(original) || !Digest.IsMatch(localized) || original == localized)
                throw new InvalidDataException($"HUD 备份校验记录无效：{name}");
            panels.Add(name, new PanelHash(original, localized));
        }
        var files = Directory.EnumerateFileSystemEntries(FileOps.Direct(backups)).Select(Path.GetFileName);
        if (!files.ToHashSet().SetEquals(panels.Keys.Select(name => name + ".json").Append(ReceiptName)))
            throw new InvalidDataException("HUD 备份目录包含未知文件或缺少原件。");
        return new Receipt(hud, version, json["translation_revision"]?.GetValue<int>() ?? 0, font, panels);
    }

    private void WriteReceipt(string folder, Receipt receipt)
    {
        var json = new { hud = receipt.Hud, hud_version = receipt.Version, translation_revision = receipt.Revision, font = receipt.Font,
            panels = receipt.Panels.ToDictionary(item => item.Key,
                item => new { original = item.Value.Original, localized = item.Value.Localized }) };
        FileOps.Write(Path.Combine(folder, ReceiptName), JsonSerializer.SerializeToUtf8Bytes(json, FileOps.JsonOptions));
    }

    private bool Verify(string folder, Receipt receipt)
    {
        var complete = true;
        foreach (var (name, hashes) in receipt.Panels)
        {
            if (FileOps.HashFile(Original(folder, name)) != hashes.Original)
                throw new InvalidDataException($"HUD 原版备份校验失败：{name}");
            var manifest = FileOps.HashFile(Manifest(name));
            var font = FileOps.HashFile(Font(name));
            if (manifest != hashes.Original && manifest != hashes.Localized)
                throw new InvalidDataException($"HUD 文件与备份记录不匹配：{name}");
            if (font is not null && font != receipt.Font)
                throw new InvalidDataException($"HUD 字体校验失败：{name}");
            complete &= manifest == hashes.Localized && font == receipt.Font;
        }
        return complete;
    }

    internal string Status()
    {
        try
        {
            if (!Directory.Exists(backups)) return "待安装";
            var receipt = ReadReceipt();
            if (!Verify(backups, receipt)) return "待恢复";
            return receipt.Version == Version && receipt.Revision == TranslationRevision ? "已安装" : "待更新";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return $"读取失败：{ex.Message}";
        }
    }

    internal string Install()
    {
        Steam.RequireClosed();
        using var operation = Lock();
        var previous = Directory.Exists(backups) ? ReadReceipt() : null;
        if (previous is not null)
        {
            if (!Verify(backups, previous)) throw new InvalidDataException("HUD 安装不完整，请先恢复原版。");
            if (previous.Version == Version && previous.Revision == TranslationRevision) return "赛中 HUD 汉化已就绪。";
        }

        var stage = Path.Combine(Path.GetDirectoryName(backups)!, $".r3e-hud-stage-{Guid.NewGuid():N}");
        var originalFolder = Path.Combine(stage, "originals");
        Directory.CreateDirectory(FileOps.Direct(originalFolder));
        try
        {
            var nativeLabels = NativeLabels();
            var originals = new Dictionary<string, byte[]>();
            var packets = new Dictionary<string, byte[]>();
            var panels = new Dictionary<string, JsonObject>();
            foreach (var name in Names)
            {
                var hadBackup = previous?.Panels.ContainsKey(name) == true;
                if (!hadBackup && File.Exists(Font(name)))
                    throw new InvalidDataException($"检测到没有备份的 HUD 汉化：{name}");
                var source = hadBackup ? Original(backups, name) : Manifest(name);
                var bytes = File.ReadAllBytes(source);
                if (hadBackup && FileOps.Hash(bytes) != previous!.Panels[name].Original)
                    throw new InvalidDataException($"HUD 原版备份在读取期间发生变化：{name}");
                originals[name] = bytes;
                panels[name] = TranslatePanel(name, bytes, nativeLabels);
                if (name == "mfd" && (panels[name]["fonts"]!.AsObject().ContainsKey("r3ecjktest") ||
                    File.Exists(FileOps.Direct(Path.Combine(Panel(name), "fonts", "r3ecjktest.ttf")))))
                    throw new InvalidDataException("检测到旧版进站菜单实验，请先用原工具恢复。");
                packets[name] = Encoding.UTF8.GetBytes(panels[name].ToJsonString(new JsonSerializerOptions(FileOps.JsonOptions)
                { WriteIndented = false }));
                FileOps.Write(Original(originalFolder, name), bytes, overwrite: false);
            }
            var font = HudFont.Create(panels, Recipe["alphabet"]!.GetValue<string>(), stage);
            var receipt = new Receipt(hud, Version, TranslationRevision, FileOps.Hash(font), Names.ToDictionary(name => name,
                name => new PanelHash(FileOps.Hash(originals[name]), FileOps.Hash(packets[name]))));
            WriteReceipt(originalFolder, receipt);

            if (previous is not null) RestoreCore(previous);
            foreach (var (name, hashes) in receipt.Panels)
                if (FileOps.HashFile(Manifest(name)) != hashes.Original || FileOps.HashFile(Font(name)) is not null)
                    throw new IOException($"HUD 文件在安装准备期间发生变化：{name}");
            Verify(originalFolder, receipt);
            Steam.RequireClosed();
            Directory.Move(originalFolder, FileOps.Direct(backups));
            try
            {
                foreach (var (name, hashes) in receipt.Panels)
                {
                    FileOps.ReplaceChecked(Font(name), font, null);
                    FileOps.ReplaceChecked(Manifest(name), packets[name], hashes.Original);
                }
                if (!Verify(backups, receipt)) throw new IOException("HUD 安装后校验失败。");
            }
            catch (Exception installError)
            {
                try { RestoreCore(ReadReceipt()); }
                catch (Exception recovery)
                {
                    throw new IOException($"HUD 安装未完成，已保留备份。恢复失败：{recovery.Message}", installError);
                }
                throw;
            }
            return "赛中 HUD 已汉化，原版文件已校验并备份。";
        }
        finally { TryDeleteDirectory(stage); }
    }

    internal string Restore()
    {
        Steam.RequireClosed();
        using var operation = Lock();
        if (!Directory.Exists(backups))
        {
            foreach (var name in Names)
            {
                if (File.Exists(Font(name)) || File.Exists(Manifest(name)) &&
                    ParsePanel(File.ReadAllBytes(Manifest(name)))["fonts"]?.AsObject().ContainsKey(FontName) == true)
                    throw new InvalidDataException($"检测到未登记备份的 HUD 汉化：{name}");
            }
            return "赛中 HUD 已是原版。";
        }
        RestoreCore(ReadReceipt());
        return "赛中 HUD 已恢复原版。";
    }

    private void RestoreCore(Receipt receipt)
    {
        Steam.RequireClosed();
        Verify(backups, receipt);
        foreach (var (name, hashes) in receipt.Panels)
        {
            var path = Manifest(name);
            if (FileOps.HashFile(path) == hashes.Original) continue;
            var bytes = File.ReadAllBytes(Original(backups, name));
            if (FileOps.Hash(bytes) != hashes.Original)
                throw new IOException($"HUD 原版备份在恢复期间发生变化：{name}");
            FileOps.ReplaceChecked(path, bytes, hashes.Localized);
        }
        foreach (var (name, hashes) in receipt.Panels)
        {
            Steam.RequireClosed();
            var font = Font(name);
            var current = FileOps.HashFile(font);
            if (FileOps.HashFile(Manifest(name)) != hashes.Original || current is not null && current != receipt.Font)
                throw new IOException($"HUD 文件在恢复期间发生变化：{name}");
            if (current is not null) File.Delete(font);
        }
        foreach (var (name, hashes) in receipt.Panels)
            if (FileOps.HashFile(Manifest(name)) != hashes.Original || FileOps.HashFile(Font(name)) is not null)
                throw new IOException($"HUD 恢复后校验失败：{name}");
        Steam.RequireClosed();
        var retired = Path.Combine(Path.GetDirectoryName(backups)!, $".r3e-hud-restored-{Guid.NewGuid():N}");
        Directory.Move(FileOps.Direct(backups), retired);
        TryDeleteDirectory(retired);
    }

    private static void TryDeleteDirectory(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Dictionary<string, string> NativeLabels()
    {
        var definitions = Recipe["nativeLabels"]!.AsObject();
        var missing = definitions.SelectMany(item => item.Value![1]!.AsArray())
            .Select(node => node!.GetValue<string>()).ToHashSet();
        var found = new Dictionary<string, string>();
        var seen = new HashSet<string>();
        var executable = File.Exists(Path.Combine(gameFiles, "RRRE64.exe")) ? "RRRE64.exe" : "RRRE.exe";
        foreach (var file in new[] { executable, "cosmo.dll" })
        {
            if (missing.Count == 0) break;
            var source = FileOps.Direct(Path.Combine(gameFiles, file));
            if (!File.Exists(source)) continue;
            using var input = File.OpenRead(source);
            if (input.Length > 64 << 20) continue;
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            foreach (var match in Regex.EnumerateMatches(Encoding.ASCII.GetString(bytes), "[A-Za-z]+"))
            {
                // Index into the bytes directly. Every ASCII match is one byte per character.
                if (match.Length > 16) continue;
                var word = Encoding.ASCII.GetString(bytes, match.Index, match.Length).ToUpperInvariant();
                if (!seen.Add(word)) continue;
                var hash = FileOps.Hash(Encoding.ASCII.GetBytes(word));
                if (missing.Remove(hash)) found[hash] = word;
                if (missing.Count == 0) break;
            }
        }
        var result = new Dictionary<string, string>();
        foreach (var (translation, definition) in definitions)
        {
            var words = definition![1]!.AsArray().Select(word => word!.GetValue<string>()).ToArray();
            if (!words.All(found.ContainsKey)) continue;
            var text = string.Join(' ', words.Select(word => found[word]));
            if (FileOps.Hash(Encoding.ASCII.GetBytes(text)) == definition[0]!.GetValue<string>())
                result[translation] = text;
        }
        return result;
    }

    private static JsonObject ParsePanel(byte[] original) =>
        JsonNode.Parse(original.AsSpan().StartsWith("\uFEFF"u8) ? original.AsSpan(3) : original.AsSpan())?.AsObject()
            ?? throw new InvalidDataException("HUD 原版文件格式不兼容。");

    internal static JsonObject TranslatePanel(string name, byte[] original, Dictionary<string, string> labels)
    {
        var panel = ParsePanel(original);
        if (panel["fonts"] is not JsonObject fonts || panel["elements"] is not JsonArray elements ||
            fonts.ContainsKey(FontName)) throw new InvalidDataException($"{name} 的 HUD 原版格式不兼容。");
        var expected = Panels[name]!.AsObject();
        var options = name == "mfd" ? Recipe["mfdOptions"]!.AsObject() : new JsonObject();
        var messages = Recipe["messageSignals"]![name]?.AsObject() ?? new JsonObject();
        var required = expected.Select(pair => pair.Key).Concat(options.Select(pair => pair.Key)).ToHashSet();
        foreach (var item in elements)
        {
            if (item is not JsonObject element || element["id"]?.GetValue<string>() is not { } id)
                throw new InvalidDataException($"{name} 的 HUD 组件格式不兼容。");
            if (!expected.ContainsKey(id) && !options.ContainsKey(id)) continue;
            if (!required.Remove(id) || element["type"]?.GetValue<string>() != "text" || !element.ContainsKey("value"))
                throw new InvalidDataException($"{name} 的 {id} HUD 组件已变化。");
            var value = element["value"];
            if (name == "instrument_pod" && id == "drsCount__match1")
            {
                var count = Expression("int", Signal("drsNumActivationsLeft"));
                if (!JsonNode.DeepEquals(value, Expression("concat", count.DeepClone(), " left")))
                    throw new InvalidDataException("DRS 剩余次数的显示规则已变化。");
                value = Expression("concat", "剩余 ", count, " 次");
            }
            if (messages[id] is { } signal && !JsonNode.DeepEquals(value, Signal(signal.GetValue<string>())))
                throw new InvalidDataException($"{name} 的 {id} HUD 消息信号已变化。");
            if (expected[id] is JsonObject table)
            {
                var seen = new HashSet<string>();
                value = TranslateValue(value, table, seen);
                if (!seen.SetEquals(table.Select(entry => entry.Key)))
                    throw new InvalidDataException($"{name} 的 {id} HUD 文案已变化。");
            }
            if (messages[id] is JsonValue sourceSignal)
                value = RacePrompt(name, id, sourceSignal.GetValue<string>());
            if (options[id] is JsonArray choices)
                value = NativeExpression(id, value, choices, labels);
            element["value"] = value?.DeepClone();
            element["fontFamily"] = FontName;
            element.Remove("fontWeight");
        }
        if (required.Count > 0) throw new InvalidDataException($"{name} 缺少 HUD 原版组件。");
        fonts[FontName] = new JsonObject();
        return panel;
    }

    private static JsonNode? TranslateValue(JsonNode? node, JsonObject table, HashSet<string> seen)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            var hash = FileOps.Hash(Encoding.UTF8.GetBytes(text));
            if (table[hash] is { } translation)
            {
                seen.Add(hash);
                return translation.DeepClone();
            }
        }
        if (node is JsonArray array)
            return new JsonArray(array.Select(child => TranslateValue(child, table, seen)).ToArray());
        var copy = node?.DeepClone();
        if (node is JsonObject source && source.ContainsKey("args"))
            copy!["args"] = TranslateValue(source["args"], table, seen);
        return copy;
    }

    private static JsonObject Signal(string signal) => new() { ["signal"] = signal };
    private static JsonObject Expression(string operation, params JsonNode?[] args) =>
        new() { ["op"] = operation, ["args"] = new JsonArray(args) };

    private static (JsonObject Matches, JsonObject Tail) WithoutPrefix(string signal, string prefix)
    {
        var tail = Expression("replace", Signal(signal), prefix, "");
        return (Expression("eq", Signal(signal), Expression("concat", prefix, tail.DeepClone())), tail);
    }

    private static JsonObject RacePrompt(string panel, string id, string signal)
    {
        var result = Signal(signal);
        if (panel == "start_procedure")
        {
            var table = id == "banner" ? "startBanners" : "startPrompts";
            if (id != "banner")
                foreach (var (prefix, pair) in Recipe["startCountdowns"]!.AsObject())
                {
                    var (matches, seconds) = WithoutPrefix(signal, prefix);
                    result = Expression("if", matches, Expression("concat",
                        pair![0]!.DeepClone(), seconds, pair[1]!.DeepClone()), result);
                }
            foreach (var (source, translation) in Recipe[table]!.AsObject().Reverse())
                result = Expression("if", Expression("eq", Signal(signal), source), translation!.DeepClone(), result);
            return result;
        }

        foreach (var (prefix, translation) in Recipe["pitDistances"]!.AsObject())
        {
            var (matches, tail) = WithoutPrefix(signal, prefix);
            var distance = Signal(signal);
            foreach (var (unit, localizedUnit) in Recipe["distanceUnits"]!.AsObject())
            {
                var number = Expression("replace", tail.DeepClone(), unit, "");
                var hasUnit = Expression("eq", tail.DeepClone(), Expression("concat", number.DeepClone(), unit));
                distance = Expression("if", hasUnit,
                    Expression("concat", translation!.DeepClone(), number, localizedUnit!.DeepClone()), distance);
            }
            result = Expression("if", matches, distance, result);
        }
        return panel == "message_log"
            ? Expression("if", Expression("eq", Signal(id[..^4] + "_sender"), ""), result, Signal(signal)) : result;
    }

    private static JsonNode? NativeExpression(string id, JsonNode? source, JsonArray choices,
        Dictionary<string, string> labels)
    {
        var signal = Recipe["mfdSignals"]![id]?.GetValue<string>();
        var valid = signal is not null ? JsonNode.DeepEquals(source, Signal(signal)) :
            id == "pitButtonText" ? JsonNode.DeepEquals(source, Expression("uppercase", Signal("pitButtonText"))) :
            source is JsonObject expression && expression["op"]?.GetValue<string>() == "if";
        if (!valid) throw new InvalidDataException($"mfd 的 {id} 状态表达式已变化。");
        var test = Expression("uppercase", source?.DeepClone());
        var translations = new Dictionary<string, string>();
        foreach (var choice in choices)
        {
            var translation = choice!.GetValue<string>();
            if (labels.TryGetValue(translation, out var original))
                translations[original] = translation;
        }
        if (id == "pitButtonText")
            foreach (var (original, translation) in Recipe["pitButtonLabels"]!.AsObject())
                translations[original] = translation!.GetValue<string>();
        var result = source?.DeepClone();
        foreach (var (original, translation) in translations.Reverse())
            result = Expression("if", Expression("eq", test.DeepClone(), JsonValue.Create(original)),
                JsonValue.Create(translation), result);
        return result;
    }
}

internal static class HudFont
{
    internal static byte[] Create(Dictionary<string, JsonObject> panels, string alphabet, string folder)
    {
        var types = new[] { "Microsoft YaHei", "DengXian", "SimHei", "SimSun" };
        var required = alphabet.EnumerateRunes().Select(rune => rune.Value).ToHashSet();
        var errors = new List<string>();
        foreach (var family in types)
        foreach (var weight in new[] { FontWeights.Bold, FontWeights.Normal }.Distinct())
        {
            var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, weight, FontStretches.Normal);
            if (!typeface.TryGetGlyphTypeface(out var source) || !source.FamilyNames.Values.Any(name =>
                name.Equals(family, StringComparison.OrdinalIgnoreCase))) continue;
            if (source.EmbeddingRights is not (FontEmbeddingRight.Installable or FontEmbeddingRight.PreviewAndPrint or
                FontEmbeddingRight.Editable)) continue;
            try
            {
                var cmap = source.CharacterToGlyphMap;
                if (!required.All(cmap.ContainsKey)) continue;
                var keep = cmap.Where(item => required.Contains(item.Key) || item.Key is >= 0xA0 and <= 0x52F ||
                    item.Key is >= 0x1E00 and <= 0x20CF).Select(item => item.Value).Distinct().ToArray();
                var bytes = source.ComputeSubset(keep);
                if (bytes.Length < 4 || !bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 1, 0, 0 }))
                    continue;
                var path = Path.Combine(folder, $"font-{Guid.NewGuid():N}.ttf");
                File.WriteAllBytes(path, bytes);
                var subset = new GlyphTypeface(new Uri(path));
                if (!required.All(subset.CharacterToGlyphMap.ContainsKey))
                    throw new InvalidDataException("生成的 HUD 字体子集缺少字符。");
                VerifyWidths(panels, subset);
                return bytes;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                errors.Add($"{family}：{ex.Message}");
            }
        }
        throw new InvalidDataException($"无法从 Windows 简体中文字体生成 HUD 字形。{string.Join("；", errors.Distinct())}");
    }

    private static void VerifyWidths(Dictionary<string, JsonObject> panels, GlyphTypeface font)
    {
        foreach (var (name, panel) in panels)
        foreach (var element in panel["elements"]!.AsArray())
        {
            if (element?["fontFamily"]?.GetValue<string>() != "r3eracezh" || element["value"] is not JsonValue value ||
                !value.TryGetValue<string>(out var text) || element["width"] is not JsonValue width ||
                !width.TryGetValue<double>(out var availableWidth))
                continue;
            if (element["fontSize"] is not JsonValue size || !size.TryGetValue<double>(out var fontSize) || fontSize <= 0)
                throw new InvalidDataException($"{name} 的 HUD 字号无效。");
            var widthUsed = text.EnumerateRunes().Sum(rune => font.AdvanceWidths[font.CharacterToGlyphMap[rune.Value]]) * fontSize;
            if (widthUsed > availableWidth)
                throw new InvalidDataException($"{name} 的 {element["id"]} 中文超出原有宽度。");
        }
    }
}
