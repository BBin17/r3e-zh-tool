using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace R3eZh;

internal sealed class HudLocalization
{
    internal const string FontName = "r3eracezh";
    private const string ReceiptName = "receipt.json";
    private const int Version = 8;
    private const int TranslationRevision = 9;
    private static readonly Regex Digest = new(@"\A[0-9a-f]{64}\z");
    private static readonly Lazy<JsonObject> Definitions =
        new(() => JsonNode.Parse(Assets.Read("HudTranslations.json"))!.AsObject());
    private static JsonObject Recipe => Definitions.Value;
    private static JsonObject Panels => Recipe["panels"]!.AsObject();
    private static IEnumerable<string> Names => Panels.Select(pair => pair.Key);

    private readonly string hud;
    private readonly string backups;
    private readonly string game;

    internal HudLocalization(string game)
    {
        this.game = game;
        var data = Path.Combine(game, "Game", "GameData");
        hud = FileOps.Direct(Path.Combine(data, "Cosmo", "hud"));
        backups = FileOps.Direct(Path.Combine(data, "General", "zh-hud-backups"));
        if (!Directory.Exists(hud) || !Directory.Exists(Path.GetDirectoryName(backups)))
            throw new DirectoryNotFoundException("未找到游戏的 HUD 或 General 文件夹。");
    }

    private sealed record PanelHash(string Original, string Localized, string Font);
    private sealed record Receipt(string Hud, int Version, int Revision, Dictionary<string, PanelHash> Panels);

    // These live messages are formatted by the game from the base translations.
    // Include the earlier target prompt for users retaining an older language pack.
    internal static string RequiredAlphabet()
    {
        var input = Assets.LoadTranslations(null);
        var table = Assets.ParseTranslations(input.Bytes, input.Signed);
        string[] keys = ["$BeatTargetTime", "$Player_Control", "$AI_Control", "$hold", "$second",
            "$MultiPlayer_ReturnToGarage", "$TryBeforeYouBuy_ReturnToStore", "$WrongWay", "$Disqualified",
            "$DeviceDisconnected", "$ScreenshotTaken", "$MP_Player_Entered_game", "$MP_Player_left_game",
            "$Saving_Replay", "$Paused", "$GOT_CONTROL", "$NewSessionBest", "$NewAlltimeBest",
            "$New_Fastest_Lap_capitalized", "$LapWillNotCount", "$InvalidLap", "$Invalid_Lap_Time_capitalized",
            "$CurrentLapTimeInvalid", "$NextLapTimeInvalid", "$Outlap", "$Outlap_capitalized",
            "$Finish_capitalized", "$Race_Finish_In"];
        var overlays = table.Where(pair => pair.Key.StartsWith("$InGame_Message_", StringComparison.Ordinal) ||
            pair.Key.StartsWith("$InGame_Overlay_", StringComparison.Ordinal) ||
            pair.Key.StartsWith("$InGame_DTMHud_Overlay_", StringComparison.Ordinal));
        var messages = keys.Select(key => table.GetValueOrDefault(key)).Concat(overlays.Select(pair => pair.Value));
        // Line breaks in multi-line notices control layout and have no glyph.
        return Recipe["alphabet"]!.GetValue<string>() + "打破目标时间" +
            string.Concat(messages).ReplaceLineEndings("");
    }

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
    private static readonly string[] PanelHistory = ["timing_panel", "pit_limiter", "status_strip",
        "mfd", "standings", "message_log", "message_box", "start_procedure",
        "ffb_graph", "instrument_pod", "chrome_trackmap", "reset", "chrome_mirror", "data_display",
        "delta_timer", "input_graph", "input_meter", "radar", "resource_bars", "session_flag",
        "starting_lights", "tires", "replay_progress", "connection_error"];
    private static HashSet<string> Expected(int version) =>
        PanelHistory.Take(version switch
        {
            1 => 3, 2 => 5, 3 or 4 => 6, 5 => 7, 6 => 8, 7 or 8 => 24,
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
        // Versions 1–7 stored a single font digest shared by every panel.
        var sharedFont = version < 8 ? json["font"]?.GetValue<string>() : null;
        var panelNode = json["panels"]?.AsObject() ?? throw new InvalidDataException("HUD 备份缺少面板记录。");
        if (!Expected(version).SetEquals(panelNode.Select(entry => entry.Key)))
            throw new InvalidDataException("HUD 备份面板或字体校验记录无效。");
        var panels = new Dictionary<string, PanelHash>();
        foreach (var (name, value) in panelNode)
        {
            var original = value?["original"]?.GetValue<string>() ?? "";
            var localized = value?["localized"]?.GetValue<string>() ?? "";
            var font = (version < 8 ? sharedFont : value?["font"]?.GetValue<string>()) ?? "";
            if (!Digest.IsMatch(original) || !Digest.IsMatch(localized) || !Digest.IsMatch(font) || original == localized)
                throw new InvalidDataException($"HUD 备份校验记录无效：{name}");
            panels.Add(name, new PanelHash(original, localized, font));
        }
        var files = Directory.EnumerateFileSystemEntries(FileOps.Direct(backups)).Select(Path.GetFileName);
        if (!files.ToHashSet().SetEquals(panels.Keys.Select(name => name + ".json").Append(ReceiptName)))
            throw new InvalidDataException("HUD 备份目录包含未知文件或缺少原件。");
        return new Receipt(hud, version, json["translation_revision"]?.GetValue<int>() ?? 0, panels);
    }

    private void WriteReceipt(string folder, Receipt receipt)
    {
        var json = new { hud = receipt.Hud, hud_version = receipt.Version, translation_revision = receipt.Revision,
            panels = receipt.Panels.ToDictionary(item => item.Key,
                item => new { original = item.Value.Original, localized = item.Value.Localized, font = item.Value.Font }) };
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
            if (font is not null && font != hashes.Font)
                throw new InvalidDataException($"HUD 字体校验失败：{name}");
            complete &= manifest == hashes.Localized && font == hashes.Font;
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
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return $"读取失败：{ex.Message}";
        }
    }

    internal string Install()
    {
        Steam.RequireClosed();
        using var operation = Lock();
        if (!Expected(Version).SetEquals(Names))
            throw new InvalidDataException("HUD 面板清单与备份版本不匹配。");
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
            var alphabet = RequiredAlphabet();
            var fonts = new Dictionary<string, byte[]>();
            var hashesByPanel = new Dictionary<string, PanelHash>();
            foreach (var group in panels.GroupBy(panel => panel.Key is "standings" or "mfd"))
            {
                var font = HudFont.Create(group, alphabet, stage, includeDriverNames: group.Key);
                var digest = FileOps.Hash(font);
                foreach (var (name, _) in group)
                {
                    fonts.Add(name, font);
                    hashesByPanel.Add(name, new PanelHash(FileOps.Hash(originals[name]), FileOps.Hash(packets[name]), digest));
                }
            }
            var receipt = new Receipt(hud, Version, TranslationRevision, hashesByPanel);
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
                    FileOps.ReplaceChecked(Font(name), fonts[name], null);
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
            if (FileOps.HashFile(Manifest(name)) != hashes.Original || current is not null && current != hashes.Font)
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

    private static readonly System.Buffers.SearchValues<byte> Letters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"u8);

    internal Dictionary<string, string> NativeLabels()
    {
        var definitions = Recipe["nativeLabels"]!.AsObject();
        var missing = definitions.SelectMany(item => item.Value![1]!.AsArray())
            .Select(node => node!.GetValue<string>()).ToHashSet();
        var found = new Dictionary<string, string>();
        var seen = new HashSet<string>();
        foreach (var source in Steam.GameBinaries(game, includeCosmo: true))
        {
            if (missing.Count == 0) break;
            if (!File.Exists(source)) continue;
            using var input = File.OpenRead(source);
            if (input.Length > 64 << 20) continue;
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            // Search raw bytes without allocating a second UTF-16 copy of each binary.
            var remaining = bytes.AsSpan();
            while (!remaining.IsEmpty)
            {
                var start = remaining.IndexOfAny(Letters);
                if (start < 0) break;
                remaining = remaining[start..];
                var length = remaining.IndexOfAnyExcept(Letters);
                if (length < 0) length = remaining.Length;
                var token = remaining[..length];
                remaining = remaining[length..];
                if (length > 16) continue;
                var word = Encoding.ASCII.GetString(token).ToUpperInvariant();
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
            if (options.ContainsKey(id))
                value = NativeExpression(id, value, labels);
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

    internal static JsonNode? NativeExpression(string id, JsonNode? source, Dictionary<string, string> labels)
    {
        var choices = Recipe["mfdOptions"]![id]!.AsArray();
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
