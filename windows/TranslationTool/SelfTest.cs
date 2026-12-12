using System.Text;

namespace R3eZh.Worksheets;

internal static class SelfTest
{
    private static void Check(bool condition, string test)
    {
        if (!condition) throw new InvalidOperationException($"自测失败：{test}");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"未拒绝错误输入，预期 {typeof(T).Name}");
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("r3e-worksheet-");
        try { Test(directory.FullName); }
        finally { directory.Delete(true); }
        Console.WriteLine("通过：工作表导出、发布过滤、多语言补丁、原件保护与拒绝路径。");
    }

    private static void Test(string root)
    {
        string PathOf(string file) => Path.Combine(root, file);
        var input = PathOf("original.jca");
        var output = PathOf("patched.jca");
        var sheet = PathOf("all.csv");
        var csv = PathOf("publish/zh.csv");
        var single = PathOf("single.csv");
        var languages = new[] { "de_DE", "en_GB", "es_ES", "fr_FR", "it_IT" };
        const string source = "A,\"B\"\r\n\r\nC\nD";
        var document = new Localization([17, 42], languages.Select(lang => new Localization.Section(lang,
            [("$Menu_Breadcrumb_Navigation", lang), ("$Example", source), ("$Keep", "keep")])).ToList());
        var original = JcaCipher.Encode(7, document.Rebuild());
        File.WriteAllBytes(input, original);
        Worksheets.Extract(input, sheet, "es_ES", true);
        var all = TranslationFormat.ReadCsv(File.ReadAllBytes(sheet)).ToList();
        Check(all.Count == 4 && all[0].Length == 9 && all[0][5] == "raw_en_GB" &&
            all[1][1] == "es_ES" && all[1][5] == "en_GB" && all[2][1] == source, "全语言");
        Worksheets.Extract(input, single, "en_GB", false);
        var rows = TranslationFormat.ReadCsv(File.ReadAllBytes(single)).ToList();
        Check(rows[0].SequenceEqual(["key", "source", "zh", "status"]) && rows[1][1] == "en_GB", "默认工作表");

        var edited = PathOf("work.csv");
        File.WriteAllText(edited, "key,source,zh,status\r\n$Keep,keep, keep ,done\r\n$Empty,x,,todo\r\n" +
            "$Example,abc,\"你好,\"\"赛车\"\"\r\n\r\n世界\",done\r\n$Unknown,x,未知,done\r\n", Encoding.UTF8);
        Worksheets.Publish(edited, csv);
        var published = TranslationFormat.ParseCsv(File.ReadAllBytes(csv), release: true);
        const string zh = "你好,\"赛车\"\r\n\r\n世界";
        Check(published.Count == 2 && published["$Example"] == zh, "过滤与多行");
        Worksheets.Patch(input, csv, output, "en_GB, es_ES");
        var (version, data) = JcaCipher.Decode(File.ReadAllBytes(output));
        var actual = Localization.Read(data);
        Check(version == 7 && actual.Prologue.SequenceEqual(document.Prologue), "版本与序言");
        foreach (var section in actual.Sections)
            Check(section.Pairs[1].Value == (section.Language is "en_GB" or "es_ES" ? zh : source) &&
                section.Pairs[2].Value == "keep", "仅改目标段");

        var invalid = PathOf("invalid.jca");
        Reject<IOException>(() => Worksheets.Patch(input, edited, input, "en_GB"));
        Reject<IOException>(() => Worksheets.Patch(input, edited, edited, "en_GB"));
        Reject<IOException>(() => Worksheets.Publish(edited, edited));
        Reject<IOException>(() => Worksheets.Extract(input, input, "en_GB", false));
        Reject<InvalidDataException>(() => Worksheets.Patch(input, csv, invalid, "unknown"));
        Reject<InvalidDataException>(() => Worksheets.Extract(input, invalid, "unknown", false));
        Reject<InvalidDataException>(() => Worksheets.Publish(csv, invalid));
        Reject<InvalidDataException>(() => Worksheets.Publish(sheet, invalid));
        Check(!File.Exists(invalid) && File.ReadAllBytes(input).SequenceEqual(original), "不留失败产物且保留原件");
    }
}
