using System.Text;
using System.Text.Json;
using static R3eZh.Release.Signing;

namespace R3eZh.Release;

internal static class SelfTest
{
    private static void Require(bool condition, string test)
    {
        if (!condition) throw new InvalidOperationException($"自测失败：{test}");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"未按预期拒绝输入，期望 {typeof(T).Name}。");
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("r3e-signing-").FullName;
        try { Test(root); }
        finally { Directory.Delete(root, recursive: true); }
        Console.WriteLine("通过：临时密钥、CSV、签名包、正式版回执、兼容标记和签名清单。");
    }

    private static void Test(string root)
    {
        string PathOf(string name) => Path.Combine(root, name);
        var pem = PathOf("private/test.pem");
        InitKey(pem);
        var key = LoadKey(pem);
        Reject<IOException>(() => InitKey(pem));
        Require(key.GetEncoded().SequenceEqual(LoadKey(pem).GetEncoded()), "私钥不可覆盖");
        if (!OperatingSystem.IsWindows())
            Require(File.GetUnixFileMode(pem) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "0600");
        InitKey(PathOf("other.pem"));
        var other = LoadKey(PathOf("other.pem"));

        var csv = PathOf("input.csv");
        foreach (var invalid in new[] { "key,target\na,b", "key,zh,x\na,b,c", "key,zh\na,b\nx,y,z",
            "key,zh\na", "key,zh\na,\"b", "key,zh\na,b\na,c", "key,zh\na,b\n\n", "key,zh\na,b\"x" })
        {
            File.WriteAllText(csv, invalid);
            Reject<InvalidDataException>(() => Pack(key, csv, root));
        }
        File.WriteAllText(csv, "key,zh\r\na,\" 你好,\r\n\r\n\"\"赛车\"\"\n \"\r\nb,好", Encoding.UTF8);
        Pack(key, csv, root);
        var pub = File.ReadAllBytes(PathOf(TranslationFormat.PublicKey));
        var pack = File.ReadAllBytes(PathOf(TranslationFormat.PackName));
        var rows = TranslationFormat.ParsePack(pack, pub);
        Require(rows.Count == 2 && rows["a"] == " 你好,\r\n\r\n\"赛车\"\n ", "保留多行、逗号、引号与空格");

        File.WriteAllText(PathOf(App), "sample app");
        File.WriteAllText(PathOf(Setup), "sample setup");
        var json = PathOf("verified.json");
        var receipt = new Receipt("0.4.3", true, true, 2, Hash("sample app"u8.ToArray()), Hash("sample setup"u8.ToArray()),
            Hash(pub), Hash(pack));
        void Write(Receipt r) => File.WriteAllText(json, JsonSerializer.Serialize(r, JsonSerializerOptions.Web));
        void Finish(string tag = "v0.4.3") => Manifest(key, root, tag, json, root);
        Reject<FileNotFoundException>(() => Finish());
        Write(receipt);
        Reject<FileNotFoundException>(() => Finish());
        Require(!File.Exists(PathOf(Marker)), "不创建标记");
        File.WriteAllText(PathOf(Marker), "key,zh\na,b");
        Reject<InvalidDataException>(() => Finish());
        Require(File.ReadAllText(PathOf(Marker)) == "key,zh\na,b", "不修改已有译文");
        File.WriteAllText(PathOf(Marker), "key,zh\n");
        var valid = File.ReadAllText(json);
        File.WriteAllText(json, valid.Replace("\"legacyPythonUpgrade\":true,", ""));
        Reject<JsonException>(() => Finish());
        foreach (var invalid in new[] { receipt with { Version = "0.4.4" }, receipt with { Official = false },
            receipt with { LegacyPythonUpgrade = false }, receipt with { Translations = 1 }, receipt with { Sha256 = "" },
            receipt with { SetupSha256 = "" }, receipt with { PublicKeySha256 = "" }, receipt with { PackSha256 = "" } })
        {
            Write(invalid);
            Reject<InvalidDataException>(() => Finish());
        }
        Write(receipt);
        Reject<InvalidDataException>(() => Finish("0.4.3"));
        Reject<InvalidDataException>(() => Manifest(other, root, "v0.4.3", json, root));
        byte[] bad = [.. pack];
        bad[^1] ^= 1;
        File.WriteAllBytes(PathOf(TranslationFormat.PackName), bad);
        Write(receipt with { PackSha256 = Hash(bad) });
        Reject<InvalidDataException>(() => Finish());
        Require(!File.Exists(PathOf(Sums)) && !File.Exists(PathOf(Signature)), "失败后未生成清单");
        File.WriteAllBytes(PathOf(TranslationFormat.PackName), pack);
        foreach (bool legacy in new[] { true, false })
        {
            if (!legacy) File.Delete(PathOf(Marker));
            Write(receipt with { LegacyPythonUpgrade = legacy });
            Finish();
            var sums = File.ReadAllBytes(PathOf(Sums));
            var expected = $"# R3E release v0.4.3\n{receipt.Sha256}  R3E-ZH-Tool.exe\n{receipt.SetupSha256}  R3E-ZH-Tool-Setup.exe\n";
            if (legacy) expected += $"{Hash("key,zh\n"u8.ToArray())}  zh-translations.csv\n";
            Require(Encoding.ASCII.GetString(sums) == expected, "清单格式");
            var signature = File.ReadAllBytes(PathOf(Signature));
            TranslationFormat.Verify(pub, [.. "R3E release manifest\0"u8, .. sums], signature);
            Reject<InvalidDataException>(() => TranslationFormat.Verify(pub, sums, signature));
        }
    }
}
