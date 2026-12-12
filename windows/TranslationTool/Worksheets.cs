using System.Text;

namespace R3eZh.Worksheets;

internal static class Worksheets
{
    // Only commit a new file after reloading and validating it. A no-overwrite move
    // also protects inputs reached through a symlink, hard link or case alias.
    private static void Save(string output, byte[] bytes, Action<byte[]> verify)
    {
        var path = Path.GetFullPath(output);
        if (Path.Exists(path)) throw new IOException("输出路径已存在，请使用不同于输入文件的新路径。");
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) file.Write(bytes);
            verify(File.ReadAllBytes(temp));
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    private static void SaveCsv(string output, List<string[]> rows, bool release)
    {
        using var buffer = new MemoryStream();
        using (var writer = new StreamWriter(buffer, new UTF8Encoding(!release, true), leaveOpen: true))
        {
            foreach (var row in rows)
            {
                writer.Write(string.Join(',', row.Select(Quote)));
                writer.Write("\r\n");
            }
        }
        Save(output, buffer.ToArray(), bytes =>
        {
            using var actual = TranslationFormat.ReadCsv(bytes, release).GetEnumerator();
            if (rows.Any(row => !actual.MoveNext() || !row.SequenceEqual(actual.Current)) || actual.MoveNext())
                throw new InvalidDataException("CSV 回读内容不一致。");
            if (release) TranslationFormat.ParseCsv(bytes, release: true);
        });

        static string Quote(string value) => value.IndexOfAny([',', '"', '\n', '\r']) < 0
            ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    internal static void Extract(string input, string output, string source, bool all)
    {
        var document = Localization.Read(JcaCipher.Decode(File.ReadAllBytes(input)).Plain);
        var language = document.Sections.SingleOrDefault(s => s.Language == source)
            ?? throw new InvalidDataException($"找不到原文语言段：{source}");
        var extra = all ? document.Sections : [];
        var lookups = extra.Select(s => s.Pairs.ToLookup(p => p.Key, p => p.Value)).ToList();
        List<string[]> rows = [["key", "source", "zh", "status", .. extra.Select(s => $"raw_{s.Language}")]];
        foreach (var (key, value) in language.Pairs)
            rows.Add([key, value, "", "todo", .. lookups.Select(l => l[key].LastOrDefault() ?? "")]);
        SaveCsv(output, rows, release: false);
        Console.WriteLine($"已导出 {language.Pairs.Count} 条 {source} 原文。语言段：{string.Join(", ", document.Sections.Select(s => s.Language))}");
    }

    internal static void Publish(string sheet, string output)
    {
        using var rows = TranslationFormat.ReadCsv(File.ReadAllBytes(sheet)).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("工作表为空。");
        var header = rows.Current.Select(s => s.Trim().ToLowerInvariant()).ToArray();
        int Column(string name) => header.Count(h => h == name) == 1 ? Array.IndexOf(header, name)
            : throw new InvalidDataException($"工作表缺少或重复列：{name}");
        int keyColumn = Column("key"), zhColumn = Column("zh"), sourceColumn = Column("source");
        List<string[]> published = [["key", "zh"]];
        int empty = 0, same = 0;
        while (rows.MoveNext())
        {
            var row = rows.Current;
            if (row.Length != header.Length) throw new InvalidDataException("工作表列数与表头不符。");
            var key = row[keyColumn].Trim();
            var zh = row[zhColumn].Trim();
            if (key.Length == 0 || zh.Length == 0) empty++;
            else if (zh == row[sourceColumn].Trim()) same++;
            else published.Add([key, zh]);
        }
        SaveCsv(output, published, release: true);
        Console.WriteLine($"发布表共 {published.Count - 1} 条。跳过空白 {empty} 条、与原文相同 {same} 条。");
    }

    internal static void Patch(string input, string csv, string output, string languages)
    {
        var targets = languages.Split(',', StringSplitOptions.TrimEntries).ToHashSet();
        var translations = TranslationFormat.ParseCsv(File.ReadAllBytes(csv));
        var (version, plain) = JcaCipher.Decode(File.ReadAllBytes(input));
        var original = Localization.Read(plain);
        if (!targets.IsSubsetOf(original.Sections.Select(s => s.Language)))
            throw new InvalidDataException($"目标语言段无效：{languages}");
        var matched = new HashSet<string>();
        int applied = 0, changed = 0;
        var patched = new Localization(original.Prologue, original.Sections.Select(section =>
        {
            if (!targets.Contains(section.Language)) return section;
            var pairs = section.Pairs.Select(pair =>
            {
                if (!translations.TryGetValue(pair.Key, out var translation)) return pair;
                matched.Add(pair.Key);
                applied++;
                if (pair.Value != translation) changed++;
                return (pair.Key, translation);
            }).ToList();
            return new Localization.Section(section.Language, pairs);
        }).ToList());
        Save(output, JcaCipher.Encode(version, patched.Rebuild()), bytes =>
        {
            var (checkVersion, data) = JcaCipher.Decode(bytes);
            var check = Localization.Read(data);
            if (checkVersion != version || !original.Prologue.SequenceEqual(check.Prologue) ||
                check.Sections.Count != patched.Sections.Count ||
                check.Sections.Zip(patched.Sections).Any(p => p.First.Language != p.Second.Language ||
                    !p.First.Pairs.SequenceEqual(p.Second.Pairs)))
                throw new InvalidDataException("JCA 回读不一致。");
        });
        Console.WriteLine($"替换 {applied} 条，实际变化 {changed} 条，未匹配 {translations.Count - matched.Count} 个键。");
        foreach (var missing in translations.Keys.Except(matched).Take(10)) Console.WriteLine($"  {missing}");
    }
}
