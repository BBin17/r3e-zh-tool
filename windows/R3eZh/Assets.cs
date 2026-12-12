using static R3eZh.TranslationFormat;

namespace R3eZh;

internal static class Assets
{
    internal const string PackName = TranslationFormat.PackName;

    internal static Stream? Open(string name) => typeof(Assets).Assembly.GetManifestResourceStream(name);
    internal static bool Has(string name)
    {
        using var stream = Open(name);
        return stream is not null;
    }

    internal static bool SignedBuild => Has(PublicKey);

    internal static byte[] Read(string name)
    {
        using var source = Open(name) ?? throw new FileNotFoundException($"缺少内置资源 {name}。");
        using var output = new MemoryStream();
        source.CopyTo(output);
        return output.ToArray();
    }

    internal static (byte[] Bytes, bool Signed, string Source) LoadTranslations(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            using var input = File.OpenRead(path);
            if (input.Length > MaxTranslation)
                throw new InvalidDataException("译文文件超过支持的大小。");
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new IOException("译文文件在读取期间发生变化。");
            return (bytes, path.EndsWith(".r3ezh", StringComparison.OrdinalIgnoreCase), path);
        }
        return SignedBuild ? (Read(PackName), true, PackName) : (Read("zh-translations.csv"), false, "内置译文");
    }

    internal static Dictionary<string, string> ParseTranslations(byte[] bytes, bool signed)
    {
        if (bytes.Length > MaxTranslation)
            throw new InvalidDataException("译文文件超过支持的大小。");
        if (!signed) return ParseCsv(bytes);
        if (!SignedBuild) throw new InvalidDataException("缺少发布公钥。");
        return ParsePack(bytes, Read(PublicKey));
    }
}
