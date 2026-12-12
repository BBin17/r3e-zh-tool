using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using R3eZh;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}
static void Reject(Action action, string message)
{
    try { action(); }
    catch (InvalidDataException) { Console.WriteLine("PASS rejected " + message); return; }
    throw new Exception("Unexpected acceptance of " + message);
}
static void CheckFont(string root, string manifest, string text)
{
    var panel = Path.GetDirectoryName(manifest)!;
    var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(root, Path.GetFileName(panel))).FullName, "test.ttf");
    File.Copy(Path.Combine(panel, "fonts", HudLocalization.FontName + ".ttf"), copy);
    var font = new System.Windows.Media.GlyphTypeface(new Uri(copy));
    Check(text.EnumerateRunes().All(r => font.CharacterToGlyphMap.TryGetValue(r.Value, out var glyph) && glyph != 0),
        $"renderable glyphs in {Path.GetFileName(panel)} ({new FileInfo(copy).Length} bytes)");
}
if (args is ["--window"]) { WindowChecks.Run(); return; }
var testText = "甲,乙\r\n\r\n\"丙\"\n\n尾";
var parsed = Assets.ParseTranslations(Encoding.UTF8.GetBytes(
    "\uFEFFkey,source,target\r\nA,,\"甲,乙\r\n\r\n\"\"丙\"\"\n\n尾\"\r\n\r\nB,,\r\n"), false);
Check(parsed.Count == 1 && parsed["A"] == testText, "BOM, quotes, CRLF, LF, blank lines and empty target");
Reject(() => Assets.ParseTranslations("key,zh\na,b\na,c"u8.ToArray(),false), "duplicate CSV key");
Reject(() => Assets.ParseTranslations("key,zh\na,\"x"u8.ToArray(),false), "unclosed CSV field");
var table = Assets.ParseTranslations(Assets.Read("zh-translations.csv"), false);
Check(table["$TrackLodNotes"].Contains("\n\n"), "track detail paragraphs");
var scripts = MenuLocalization.Scripts();
Check(scripts.Overlay.Contains("aria-label") && !scripts.Overlay.Contains("/* TRANSLATIONS */"), "embedded menu");
Check(MenuLocalization.AttachedLabels(JsonNode.Parse("""{"active":true,"labels":[]}""")) == 0 &&
    MenuLocalization.AttachedLabels(JsonNode.Parse("""{"active":false,"labels":[]}""")) is null &&
    MenuLocalization.AttachedLabels(JsonNode.Parse("""{"active":true}""")) is null,
    "attribute-only observer stays attached, invalid or inactive pages do not");
Check(MenuLocalization.SafeRoute("/users/driver/profile") == "/users/<用户>", "private profile route redacted");
DataChecks.Run();
SteamChecks.Run();
await WorkflowChecks.Run();
await UpdateChecks.Run();
var output = Environment.GetEnvironmentVariable("R3E_TEST_OUTPUT");
if (!string.IsNullOrWhiteSpace(output))
{
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output,"overlay-test.js"),scripts.Overlay);
    File.WriteAllText(Path.Combine(output,"table-test.json"),JsonSerializer.Serialize(table));
}
if (args.Length == 0) return;
if (args is not ["--copy-from", var source]) throw new ArgumentException("Expected --copy-from <RaceRoom installation>");
Steam.RequireClosed();
MenuLocalization.CheckPort();
var root = Directory.CreateTempSubdirectory("r3e-regression-").FullName;
try
{
    // All writes go to a fresh game-shaped test directory. Never install into the source.
    var game = Path.Combine(root,"steamapps","common","RaceRoom");
    var data = Path.Combine(game,"Game","GameData");
    var src = Path.Combine(Path.GetFullPath(source),"Game","GameData");
    var general = Path.Combine(data,"General");
    Directory.CreateDirectory(general);
    var app = Path.GetFullPath(Path.Combine(src,"..","..","..","..","appmanifest_211500.acf"));
    if (File.Exists(app)) File.Copy(app, Path.Combine(root,"steamapps","appmanifest_211500.acf"));
    void Copy(string name)
    {
        var dest = Path.Combine(data,name);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(Path.Combine(src,name),dest);
    }
    Copy("General/Localization.jca");
    var sourceRoot = Path.GetFullPath(source);
    foreach (var file in Steam.GameBinaries(sourceRoot, includeCosmo: true).Where(File.Exists))
    {
        if (new FileInfo(file).Length > 64 << 20) continue;
        var dest = Path.Combine(game, Path.GetRelativePath(sourceRoot, file));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(file, dest);
    }
    foreach (var dir in new[] {"General/zh-patch-backups","General/zh-hud-backups"})
        if (Directory.Exists(Path.Combine(src,dir)))
            foreach (var f in Directory.GetFiles(Path.Combine(src,dir)))
                if (Path.GetExtension(f) is ".json" or ".jca") Copy(Path.Combine(dir, Path.GetFileName(f)));
    var receiptPath = Path.Combine(general,"zh-hud-backups","receipt.json");
    if (File.Exists(receiptPath))
    {
        var old = JsonNode.Parse(File.ReadAllBytes(receiptPath))!;
        old["hud"] = Path.Combine(data,"Cosmo","hud");
        File.WriteAllText(receiptPath,old.ToJsonString());
    }
    var recipe = JsonNode.Parse(Assets.Read("HudTranslations.json"))!;
    var panels = new Dictionary<string,string>();
    foreach (var (name,_) in recipe["panels"]!.AsObject())
    {
        var dir = new[]{"hud","message_box","error","replay"}.Select(a=>Path.Combine("Cosmo",a,name))
            .Single(x=>File.Exists(Path.Combine(src,x,"manifest.json")));
        var manifest = Path.Combine(dir,"manifest.json");
        Copy(manifest);
        panels[name]=Path.Combine(data,manifest);
        var font = Path.Combine(dir,"fonts","r3eracezh.ttf");
        if (File.Exists(Path.Combine(src,font))) Copy(font);
    }
    foreach (var name in DashboardLocalization.Names)
    {
        var dir = Path.Combine("Cosmo", "datadisplays", name);
        var manifest = Path.Combine(dir, "manifest.json");
        if (!File.Exists(Path.Combine(src, manifest))) continue;
        Copy(manifest);
        panels.Add(name, Path.Combine(data, manifest));
        var font = Path.Combine(dir, "fonts", HudLocalization.FontName + ".ttf");
        if (File.Exists(Path.Combine(src, font))) Copy(font);
    }
    var b = new BaseLocalization(game);
    var hud = new HudLocalization(game);
    var originals = panels.ToDictionary(x=>x.Key,x=>FileOps.HashFile(x.Value));
    if (File.Exists(receiptPath))
        foreach(var (name,rec) in JsonNode.Parse(File.ReadAllBytes(receiptPath))!["panels"]!.AsObject())
            originals[name]=rec!["original"]!.GetValue<string>();
    Console.WriteLine("Previous HUD " + hud.Status());
    Console.WriteLine(hud.Install());
    Check(hud.Status()=="已安装" && hud.Install().Contains("已就绪"), "HUD install and cache");
    DashboardChecks.Run(panels);
    var enrolled = JsonNode.Parse(File.ReadAllBytes(receiptPath))!["panels"]!.AsObject();
    var dashboard = enrolled.Select(entry => entry.Key).FirstOrDefault(DashboardLocalization.IsKnown);
    if (dashboard is not null)
    {
        var manifest = panels[dashboard];
        File.Move(manifest, manifest + ".held");
        try
        {
            Check(hud.Status().StartsWith("读取失败"), "missing enrolled dashboard detected");
            Reject(() => hud.Restore(), "restore with missing enrolled dashboard");
        }
        finally { File.Move(manifest + ".held", manifest); }
        Check(hud.Status() == "已安装", "rejected restore left all panels intact");
    }
    foreach (var name in new[] { "message_log", "message_box" })
        CheckFont(root, panels[name], table["$BeatTargetTime"] + " 1:19.062 " + table["$Player_Control"] +
            "打破目标时间" + table["$Saving_Replay"] + table["$NewAlltimeBest"] + table["$NewSessionBest"] +
            table["$InvalidLap"] + table["$Paused"] + HudLocalization.RequiredAlphabet());
    foreach (var name in new[] { "standings", "mfd" })
    {
        CheckFont(root, panels[name], "Z. 张晓宇陈林王龍賽車");
        var original = JsonNode.Parse(File.ReadAllBytes(Path.Combine(general, "zh-hud-backups", name + ".json")))!;
        var updated = JsonNode.Parse(File.ReadAllBytes(panels[name]))!;
        string[] ids = name == "standings" ? ["name", "namePlayer", "lbName", "lbNamePlayer"]
            : ["relativeName", "userName", "lapSelName"];
        foreach (var id in ids)
        {
            JsonNode Field(JsonNode panel) => panel["elements"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == id)!;
            var expected = Field(original).AsObject();
            expected["fontFamily"] = HudLocalization.FontName;
            expected.Remove("fontWeight");
            Check(JsonNode.DeepEquals(expected, Field(updated)), $"{name}.{id} changes font only");
        }
    }
    foreach(var (name,path) in panels)
    {
        if (DashboardLocalization.IsKnown(name)) continue;
        var elements=JsonNode.Parse(File.ReadAllBytes(path))!["elements"]!.AsArray();
        if (recipe["formatSuffixes"]![name] is JsonObject suffixes)
        {
            var original = JsonNode.Parse(File.ReadAllBytes(Path.Combine(general, "zh-hud-backups", name + ".json")))!;
            foreach (var (id, map) in suffixes)
            {
                var expected = original["elements"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == id)!;
                expected["fontFamily"] = HudLocalization.FontName;
                expected.AsObject().Remove("fontWeight");
                expected["format"]!["suffix"] = map!.AsObject().Single().Value!.DeepClone();
                var actual = elements.Single(x => x!["id"]!.GetValue<string>() == id);
                Check(JsonNode.DeepEquals(expected, actual), $"{name}.{id} changes suffix and font only");
            }
        }
        foreach (var (id,map) in recipe["panels"]![name]!.AsObject())
        {
            var el=elements.Single(x=>x!["id"]!.GetValue<string>()==id)!;
            if (el["fontFamily"]?.GetValue<string>()!="r3eracezh") throw new Exception(name+"."+id+" font");
            if(map is JsonObject labels && labels.Count==1 && el["value"] is JsonValue actual &&
                actual.GetValue<string>()!=labels.First().Value!.GetValue<string>()) throw new Exception(id);
            if (id=="drsCount__match1" && el["value"]!["args"]![0]!.GetValue<string>()!="剩余 ") throw new Exception(id);
        }
    }
    Console.WriteLine(hud.Restore());
    Check(panels.All(x=>FileOps.HashFile(x.Value)==originals[x.Key]),"restored "+panels.Count+" HUD panels byte-for-byte");
    Check(hud.Restore().Contains("已是原版"), "repeat restore leaves original panels intact");
    // Simulate a game update in this disposable copy. Leave one dashboard unknown and all others missing.
    var dashboards = panels.Where(entry => DashboardLocalization.IsKnown(entry.Key)).ToArray();
    foreach (var (_, path) in dashboards) File.Move(path, path + ".original");
    if (dashboards.Length > 0) File.WriteAllText(dashboards[0].Value, "unrecognized dashboard");
    Console.WriteLine(hud.Install());
    Check(hud.Status() == "已安装", "clean installation with regenerated fonts");
    var restoredPanels = JsonNode.Parse(File.ReadAllBytes(receiptPath))!["panels"]!.AsObject();
    Check(restoredPanels.Count == recipe["panels"]!.AsObject().Count &&
        !restoredPanels.Any(entry => DashboardLocalization.IsKnown(entry.Key)), "missing or unknown dashboards skipped");
    if (dashboards.Length > 0)
    {
        var path = dashboards[0].Value;
        Check(File.ReadAllText(path) == "unrecognized dashboard", "unknown dashboard left intact");
        File.Move(path + ".original", path, overwrite: true);
        if (DashboardLocalization.Supports(dashboards[0].Key, File.ReadAllBytes(path)))
        {
            Check(hud.Status() == "待更新", "newly available dashboard invalidates cache");
            Console.WriteLine(hud.Install());
            Check(hud.Status() == "已安装", "optional dashboard enrolled during update");
        }
    }
    Console.WriteLine(hud.Restore());
    foreach (var (_, path) in dashboards.Skip(1)) File.Move(path + ".original", path);
    Check(panels.All(x=>FileOps.HashFile(x.Value)==originals[x.Key]), "clean HUD restoration");
    if (b.Inspect().Patched) Console.WriteLine(b.Restore());
    var hash = FileOps.HashFile(b.FilePath);
    Localization Read() => Localization.Read(JcaCipher.Decode(File.ReadAllBytes(b.FilePath)).Plain);
    var before=Read();
    var plain=before.Rebuild();
    Reject(()=>Localization.Read([..plain,1,0,0,0,65,0]),"unpaired language record");
    var custom=Path.Combine(root,"custom.csv");
    File.WriteAllText(custom,"key,zh\n$Menu_Shared_Kph,自定义公里\n");
    b.Install(custom,Console.WriteLine);
    b.Install(null,Console.WriteLine);
    var after=Read();
    foreach(var original in before.Sections)
    {
        var current=after.Sections.Single(x=>x.Language==original.Language);
        var expected=original.Pairs.Select(item=>{
            if (!Localization.TargetLanguages.Contains(original.Language)) return item;
            if (table.TryGetValue(item.Key,out var value)) return (item.Key,value);
            if (original.Language=="es_ES" && item.Value=="** VACÍO **" &&
                before.Sections.Single(x=>x.Language=="en_GB").Pairs.Any(p=>p.Key==item.Key && string.IsNullOrWhiteSpace(p.Value)))
                return (item.Key,"");
            return item;
        });
        Check(expected.SequenceEqual(current.Pairs), "full comparison "+original.Language);
    }
    Check(b.Inspect().Matched==table.Count && b.Install(null,Console.WriteLine).Contains("跳过"),"match count and cache");
    Console.WriteLine(b.Restore());
    Check(FileOps.HashFile(b.FilePath)==hash,"base restored byte-for-byte");
}
finally { Directory.Delete(root,true); }
