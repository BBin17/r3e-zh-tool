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
            CheckSuffixes();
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
            "or" => node["args"]!.AsArray().Any(arg => bool.Parse(Display(arg!, signals))).ToString(),
            "if" => bool.Parse(Arg(0)) ? Arg(1) : Arg(2),
            "replace" => Arg(0).Replace(Arg(1), Arg(2)),
            "concat" => string.Concat(node["args"]!.AsArray().Select(child => Display(child!, signals))),
            _ => throw new Exception("Unknown HUD expression")
        };
    }

    private static void CheckSuffixes()
    {
        var panel = JsonNode.Parse("""
            {"fonts":{}, "elements":[
                {"id":"editMode__label","type":"text","value":"RESOURCE BARS"},
                {"id":"fuelLaps","type":"text","format":{"mode":"fixed","digits":1,"suffix":" laps"},"value":{"signal":"fuel"}},
                {"id":"batteryLaps","type":"text","format":{"mode":"fixed","digits":1,"suffix":" laps"},"value":{"signal":"battery"}},
                {"id":"energyLaps","type":"text","format":{"mode":"fixed","digits":1,"suffix":" laps"},"value":{"signal":"energy"}}
            ]}
            """)!;
        JsonObject Translate() => HudLocalization.TranslatePanel("resource_bars", JsonSerializer.SerializeToUtf8Bytes(panel), []);
        var result = Translate();
        for (var i = 1; i <= 3; i++)
        {
            var expected = panel["elements"]![i]!.DeepClone();
            expected["fontFamily"] = HudLocalization.FontName;
            expected["format"]!["suffix"] = " 圈";
            Check(JsonNode.DeepEquals(expected, result["elements"]![i]), $"resource suffix {i} preserves signal and digits");
        }
        panel["elements"]![1]!["format"]!["suffix"] = " seconds";
        try { Translate(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Unexpected resource suffix accepted");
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
        Check(Prompt("Stay on the left") == "保持在左侧" && Prompt("Too fast") == "车速过快" &&
            Prompt("Off the pace for too long") == "长时间未跟上车阵" &&
            Prompt("Moved back in 3 s") == "3 秒后将被移至队尾" &&
            Prompt("You leave 12 s after your group's green") == "本组绿旗亮起 12 秒后再出发" &&
            Prompt("Start offence in 10 s") == "10 秒后将判发车违规" &&
            Prompt("Start offence in 10 laps") == "Start offence in 10 laps", "additional grid prompts and suffix checks");
        var banner = Message("start_procedure", "banner", "START PROCEDURE",
            new() { ["banner"] = "spBanner", ["detail"] = "spDetail", ["instruction"] = "spInstruction" });
        Check(Display(banner, new() { ["spBanner"] = "FORMATION LAP IN 4" }) == "4 秒后开始编队圈" &&
            Display(banner, new() { ["spBanner"] = "GREEN" }) == "绿旗", "formation lap countdown and green flag");
        JsonNode.Parse(prompt.ToJsonString());
        var alphabet = HudLocalization.RequiredAlphabet();
        var input = Assets.LoadTranslations(null);
        var titles = Assets.ParseTranslations(input.Bytes, input.Signed);
        Check(titles["$SplashScreen_MotD_Header2"] == "弯心猎手" &&
            titles["$Menu_MediaItemOverlay_ApexHunt"] == "弯心猎手", "Apex Hunt headings");
        Check(titles["$InGame_DTMHud_Overlay_QualifyingStatus_DriverMark_In"] == "晋级" &&
            titles["$InGame_DTMHud_Overlay_QualifyingStatus_DriverMark_Out"] == "淘汰" &&
            titles["$Qualify_Session"] == "排位赛" && titles["$Portal_MpServerInfo_Ranked"] == "积分赛" &&
            !titles.ContainsKey("$TimingScreen_GridHeader_BallastWeight_Text"),
            "qualifying status, ranked races and unmodified BOP");
        Check(titles["$gameplay_setting_success_weight_bool_display_name"] == "成绩配重" &&
            titles["$gameplay_setting_flag_type_all_visual_only"] == "仅显示旗帜" &&
            titles["$InGame_GarageScreen_CarSetup_BoxSteering_Option_SteeringLock_Text"] == "前轮最大转角" &&
            titles["$InGame_GarageScreen_CarSetup_BoxDifferential_Option_Power_Text"] == "加速锁止" &&
            titles["$Portal_Multiplayer_HideFull"] == "已满员",
            "ballast, steering lock, differential and full servers");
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
        Check(titles.Values.SelectMany(v => v).Where(c => c is >= '\u3400' and <= '\u9fff').Distinct().All(alphabet.Contains),
            "message fonts cover every translated Han character");
        foreach (var key in new[] { "$YellowFlag_return", "$YellowFlag_positions", "$CONTROL_WHEN_PLAYER_CROSSES",
            "$CONTROL_WHEN_LEADER_CROSSES", "$PRIVATE_START", "$ServeWithin", "$BeatTargetTime", "$Player_Control", "$AI_Control", "$WrongWay",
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
        Write(10, 10);
        Check(hud.Status().StartsWith("读取失败"), "unknown HUD version rejected");
        var current = JsonNode.Parse(File.ReadAllBytes(receipt))!.AsObject();
        current["hud_version"] = 8;
        current["translation_revision"] = 8;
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
        Check(hud.Status() == "待更新", "HUD v8 revision 9 needs dashboard support");
        current["hud_version"] = 9;
        current["translation_revision"] = 10;
        File.WriteAllText(receipt, current.ToJsonString());
        Check(hud.Status() == "已安装", "HUD v9 accepts a game without dashboards");
        var unknown = "dd_unrecognized";
        var record = current["panels"]!.AsObject();
        record[unknown] = record["standings"]!.DeepClone();
        File.WriteAllText(receipt, current.ToJsonString());
        Check(hud.Status().Contains("备份面板"), "unrecognized dashboard rejected in v9 receipt");
        record.Remove(unknown);
        File.WriteAllText(receipt, current.ToJsonString());
        var driverFont = Path.Combine(cosmo, "hud", "standings", "fonts", "r3eracezh.ttf");
        File.WriteAllText(driverFont, "font");
        Check(hud.Status().StartsWith("读取失败"), "swapped driver font rejected");
        File.WriteAllText(driverFont, "names");
        File.WriteAllText(Path.Combine(backups, "message_box.json"), "damaged");
        Check(hud.Status().StartsWith("读取失败"), "invalid HUD original reported without throwing");
    }
}
