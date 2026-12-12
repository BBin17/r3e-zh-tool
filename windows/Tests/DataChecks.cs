using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3eZh;

internal static class DataChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
        Console.WriteLine("PASS " + message);
    }

    internal static void Run()
    {
        var game = Directory.CreateTempSubdirectory("r3e-data-").FullName;
        try
        {
            var data = Path.Combine(game, "Game", "GameData");
            Directory.CreateDirectory(Path.Combine(data, "General"));
            Directory.CreateDirectory(Path.Combine(data, "Cosmo", "hud"));
            var hud = new HudLocalization(game);
            CheckLabels(game, hud);
            CheckMessages();
            CheckReceipts(data, hud);
            CheckBackups(game);
        }
        finally { Directory.Delete(game, true); }
    }

    private static void CheckBackups(string game)
    {
        var text = new BaseLocalization(game);
        Directory.CreateDirectory(text.BackupPath);
        var document = new Localization([1, 2], new[] { "de_DE", "en_GB", "es_ES", "fr_FR", "it_IT" }
            .Select(language => new Localization.Section(language,
                [("$Menu_Breadcrumb_Navigation", language), ("$Example", "Example")])).ToList());
        var original = JcaCipher.Encode(1, document.Rebuild());
        foreach (var section in document.Sections.Where(s => Localization.TargetLanguages.Contains(s.Language)))
            section.Pairs[1] = ("$Example", "示例");
        var patched = JcaCipher.Encode(1, document.Rebuild());
        File.WriteAllBytes(text.FilePath, patched);
        var hash = FileOps.Hash(original);
        var output = FileOps.Hash(patched);
        var good = Path.Combine(text.BackupPath, "good.jca");
        var bad = Path.Combine(text.BackupPath, "bad.jca");
        File.WriteAllBytes(good, original);
        File.WriteAllText(bad, "damaged");
        var manifest = new
        {
            backups = new[] { "good.jca", "bad.jca" }.Select(file => new { file, sha256 = hash }),
            installs = new[] { new { build = (string?)null, backup_sha256 = hash, output_sha256 = output } }
        };
        File.WriteAllBytes(Path.Combine(text.BackupPath, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(manifest));
        Check(text.Inspect() is { Patched: true, CanRestore: true }, "corrupt latest copy falls back to verified original");
        // The installer uses FileStream.Lock, which is unsupported on macOS.
        if (!OperatingSystem.IsMacOS())
        {
            var csv = Path.Combine(game, "sample.csv");
            File.WriteAllText(csv, "key,zh\n$Example,示例\n");
            text.Install(csv, Console.WriteLine);
            text.Restore();
            Check(FileOps.HashFile(text.FilePath) == hash && File.ReadAllText(bad) == "damaged",
                "cleanup keeps corrupt backup and restore writes exact original");
            File.WriteAllBytes(text.FilePath, patched);
        }
        File.Delete(good);
        Check(!text.Inspect().CanRestore, "corrupt sole original is unusable");
        if (OperatingSystem.IsMacOS()) return;
        try { text.Restore(); }
        catch (IOException ex) when (ex.InnerException is InvalidDataException)
        {
            Check(FileOps.HashFile(text.FilePath) == output && File.ReadAllText(bad) == "damaged",
                "failed restore leaves game and corrupt copy untouched");
            return;
        }
        throw new Exception("Accepted corrupt original");
    }

    private static void CheckLabels(string game, HudLocalization hud)
    {
        var root = Path.Combine(game, "Game");
        var x64 = Directory.CreateDirectory(Path.Combine(root, "x64")).FullName;
        var dxvk = Directory.CreateDirectory(Path.Combine(root, "x64dxvk")).FullName;
        File.WriteAllText(Path.Combine(x64, "RRRE64.exe"), "ON\0REQUEST");
        File.WriteAllText(Path.Combine(x64, "cosmo.dll"), "off PIT");
        File.WriteAllText(Path.Combine(dxvk, "RRRE64.exe"), "Auto stop");
        File.WriteAllText(Path.Combine(dxvk, "cosmo.dll"), "CANCEL");
        File.WriteAllText(Path.Combine(root, "RRRE64.exe"), "YES");
        File.WriteAllText(Path.Combine(root, "RRRE.exe"), "no");
        File.WriteAllText(Path.Combine(root, "cosmo.dll"), "Repair");
        var labels = hud.NativeLabels();
        Check(labels["开启"] == "ON" && labels["关闭"] == "OFF" && labels["自动"] == "AUTO" &&
            labels["是"] == "YES" && labels["否"] == "NO" && labels["修理"] == "REPAIR" &&
            labels["请求进站"] == "REQUEST PIT STOP" && labels["取消进站"] == "CANCEL PIT STOP",
            "verified native words across x64, DXVK and legacy binaries");
        using (var file = File.OpenWrite(Path.Combine(x64, "RRRE64.exe"))) file.SetLength((64 << 20) + 1);
        Check(!hud.NativeLabels().ContainsKey("请求进站"), "oversized executable skipped, incomplete phrase omitted");

        var source = JsonNode.Parse("""{"op":"uppercase","args":[{"signal":"pitButtonText"}]}""");
        var button = HudLocalization.NativeExpression("pitButtonText", source, labels)!;
        string Action(string text) => Display(button, new() { ["pitButtonText"] = text });
        Check(Action("Pit in request") == "请求进站" && Action("Cancel pit request") == "取消进站请求" &&
            Action("Request pit stop") == "请求进站" && Action("Cancel pit stop") == "取消进站" &&
            Action("Other") == "OTHER", "current and legacy pit actions preserve unknown expressions");
    }

    // Evaluate the subset of the game's expression language emitted for live messages.
    private static string Display(JsonNode node, Dictionary<string, string> signals)
    {
        if (node is JsonValue) return node.GetValue<string>();
        if (node["signal"] is { } signal) return signals[signal.GetValue<string>()];
        string Arg(int i) => Display(node["args"]![i]!, signals);
        return node["op"]!.GetValue<string>() switch
        {
            "uppercase" => Arg(0).ToUpperInvariant(),
            "eq" => (Arg(0) == Arg(1)).ToString(),
            "if" => bool.Parse(Arg(0)) ? Arg(1) : Arg(2),
            "replace" => Arg(0).Replace(Arg(1), Arg(2)),
            "concat" => string.Concat(node["args"]!.AsArray().Select(child => Display(child!, signals))),
            _ => throw new Exception("Unknown HUD expression")
        };
    }

    private static void CheckMessages()
    {
        static JsonNode Message(string panel, string id, string title, Dictionary<string, string> signals)
        {
            var elements = signals.Select(pair => new { id = pair.Key, type = "text", value = (object)new { signal = pair.Value } })
                .Append(new { id = "editMode__label", type = "text", value = (object)title });
            var original = JsonSerializer.SerializeToUtf8Bytes(new { fonts = new { }, elements });
            var result = HudLocalization.TranslatePanel(panel, original, []);
            return result["elements"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == id)!["value"]!;
        }
        var message = Message("message_log", "msg2Text", "MESSAGE LOG",
            Enumerable.Range(0, 8).ToDictionary(i => $"msg{i}Text", i => $"msg{i}_text"));
        foreach (var (text, expected) in new[]
        {
            ("Pit speed limit in: 0.5m", "距维修区限速线还有 0.5 米"),
            ("Pit speed limit in: 24ft", "距维修区限速线还有 24 英尺"),
            ("Pit box in: 8m", "距维修位还有 8 米"),
            ("Pit box in: 4yd", "Pit box in: 4yd"),
            ("Example: Pit box in: 8m", "Example: Pit box in: 8m")
        })
        {
            string Log(string sender) => Display(message, new() { ["msg2_text"] = text, ["msg2_sender"] = sender });
            Check(Log("") == expected && Log("Player") == text, "system vs player message " + text);
        }
        var prompt = Message("start_procedure", "instruction", "START PROCEDURE",
            new() { ["banner"] = "spBanner", ["detail"] = "spDetail", ["instruction"] = "spInstruction" });
        string Prompt(string text) => Display(prompt, new() { ["spInstruction"] = text });
        Check(Prompt("Close up") == "缩短与前车的距离" && Prompt("Race!") == "比赛开始！" &&
            Prompt("AI is driving. You take over in 2") == "电脑驾驶，2 秒后接管" && Prompt("Other") == "Other",
            "start instruction and live countdown");
        var alphabet = HudLocalization.RequiredAlphabet();
        var input = Assets.LoadTranslations(null);
        var titles = Assets.ParseTranslations(input.Bytes, input.Signed);
        Check(titles["$BeatTargetTime"] == "目标圈速" && "打破目标时间 1:19.062".All(alphabet.Contains),
            "target lap and earlier pack glyphs");
        Check(titles["$MP_Player_Entered_game"] == "已加入房间" && titles["$MP_Player_left_game"] == "已离开房间" &&
            "已加入离开房间".All(alphabet.Contains), "room notices without trailing punctuation");
        Check(titles["$Saving_Replay"] == "正在保存回放" && titles["$NewAlltimeBest"] == "刷新历史最快圈" &&
            !alphabet.Any(char.IsControl), "replay and record prompts, no control glyphs");
        var box = Message("message_box", "message", "", new() { ["message"] = "messageBoxText" });
        var best = titles["$NewAlltimeBest"];
        foreach (var text in new[] { best, best + "\n1232", best + " 1:19.062", titles["$Saving_Replay"] })
        {
            var popup = Display(box, new() { ["messageBoxText"] = text });
            var log = Display(message, new() { ["msg2_text"] = text, ["msg2_sender"] = "" });
            Check(popup == text && log == text, "HUD preserves message " + text.ReplaceLineEndings("\\n"));
        }
        foreach (var key in new[] { "$BeatTargetTime", "$Player_Control", "$AI_Control", "$WrongWay",
            "$Disqualified", "$DeviceDisconnected", "$ScreenshotTaken", "$NewSessionBest", "$Saving_Replay",
            "$NewAlltimeBest", "$InvalidLap", "$Paused", "$CurrentLapTimeInvalid", "$NextLapTimeInvalid",
            "$New_Fastest_Lap_capitalized", "$InGame_DTMHud_Overlay_InvalidLap_ExcessiveForce_Description" })
            Check(titles[key].All(alphabet.Contains), "HUD glyphs " + key);
        foreach (var key in new[] { "$MultiPlayer_ReturnToGarage", "$TryBeforeYouBuy_ReturnToStore" })
            Check($"{titles["$hold"]} ESC 1 {titles["$second"]}: {titles[key]}".All(alphabet.Contains), "HUD glyphs " + key);
    }

    private static void CheckReceipts(string data, HudLocalization hud)
    {
        var cosmo = Path.Combine(data, "Cosmo");
        var backups = Directory.CreateDirectory(Path.Combine(data, "General", "zh-hud-backups")).FullName;
        var receipt = Path.Combine(backups, "receipt.json");
        var panels = new Dictionary<string, object>();
        var names = new[] { "timing_panel", "pit_limiter", "status_strip", "mfd", "standings",
            "message_log", "message_box", "start_procedure" };
        var catalog = JsonNode.Parse(Assets.Read("HudTranslations.json"))!["panels"]!.AsObject();
        void Write(int version, int revision) => File.WriteAllBytes(receipt, JsonSerializer.SerializeToUtf8Bytes(new
        {
            hud = Path.Combine(cosmo, "hud"), hud_version = version, translation_revision = revision,
            font = FileOps.Hash("font"u8.ToArray()), panels
        }));
        foreach (var (version, count) in new[] { (1, 3), (2, 5), (3, 6), (4, 6), (5, 7), (6, 8), (7, 24) })
        {
            foreach (var name in version == 7 ? catalog.Select(x => x.Key) : names.Take(count))
            {
                if (panels.ContainsKey(name)) continue;
                var parent = name switch { "message_box" => name, "connection_error" => "error",
                    "replay_progress" => "replay", _ => "hud" };
                var panel = Path.Combine(cosmo, parent, name);
                Directory.CreateDirectory(Path.Combine(panel, "fonts"));
                File.WriteAllText(Path.Combine(panel, "fonts", "r3eracezh.ttf"), "font");
                File.WriteAllText(Path.Combine(panel, "manifest.json"), "translated");
                File.WriteAllText(Path.Combine(backups, name + ".json"), name);
                panels[name] = new { original = FileOps.Hash(Encoding.UTF8.GetBytes(name)),
                    localized = FileOps.Hash("translated"u8.ToArray()) };
            }
            Write(version, 6);
            Check(panels.Count == count && hud.Status() == "待更新", $"HUD v{version} recognized, update required");
        }
        Write(7, 7);
        Check(hud.Status() == "待更新", "previous shared font needs regeneration");
        Write(8, 7);
        Check(hud.Status().StartsWith("读取失败"), "missing per-panel font hash rejected");
        Write(9, 8);
        Check(hud.Status().StartsWith("读取失败"), "unknown HUD version rejected");
        var current = JsonNode.Parse(File.ReadAllBytes(receipt))!.AsObject();
        current["hud_version"] = 8;
        current.Remove("font");
        foreach (var (name, panel) in current["panels"]!.AsObject())
        {
            var bytes = Encoding.UTF8.GetBytes(name is "standings" or "mfd" ? "names" : "font");
            if (name is "standings" or "mfd")
                File.WriteAllBytes(Path.Combine(cosmo, "hud", name, "fonts", "r3eracezh.ttf"), bytes);
            panel!["font"] = FileOps.Hash(bytes);
        }
        File.WriteAllText(receipt, current.ToJsonString());
        Check(hud.Status() == "待更新", "HUD v8 revision 8 needs regenerated message fonts");
        current["translation_revision"] = 9;
        File.WriteAllText(receipt, current.ToJsonString());
        Check(hud.Status() == "已安装", "HUD v8 revision 9 with separate driver fonts");
        var driverFont = Path.Combine(cosmo, "hud", "standings", "fonts", "r3eracezh.ttf");
        File.WriteAllText(driverFont, "font");
        Check(hud.Status().StartsWith("读取失败"), "swapped driver font rejected");
        File.WriteAllText(driverFont, "names");
        File.WriteAllText(Path.Combine(backups, "message_box.json"), "damaged");
        Check(hud.Status().StartsWith("读取失败"), "invalid HUD original reported without throwing");
    }
}
