using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace R3eZh;

internal static class Assets
{
    internal const string PackName = "zh-translations.r3ezh";
    private const string PublicKey = "release-signing.pub";
    private static readonly byte[] PackHeader = "R3E-ZH\x01"u8.ToArray();
    private const int MaxTranslation = 16 * 1024 * 1024;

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

    internal static void Verify(byte[] message, byte[] signature)
    {
        if (!SignedBuild || signature.Length != 64)
            throw new InvalidDataException("缺少发布公钥或签名格式无效。");
        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(Read(PublicKey), 0));
        verifier.BlockUpdate(message, 0, message.Length);
        if (!verifier.VerifySignature(signature))
            throw new InvalidDataException("发布签名验证失败。");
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
        if (signed)
        {
            if (bytes.Length <= PackHeader.Length + 64 || !bytes.AsSpan().StartsWith(PackHeader))
                throw new InvalidDataException("译文包格式无效。");
            Verify(bytes[..^64], bytes[^64..]);
            using var zip = new ZLibStream(new MemoryStream(bytes, PackHeader.Length,
                bytes.Length - PackHeader.Length - 64), CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[65536];
            int count;
            while ((count = zip.Read(buffer)) > 0)
            {
                if (output.Length + count > MaxTranslation)
                    throw new InvalidDataException("解压后的译文超过支持的大小。");
                output.Write(buffer, 0, count);
            }
            var translations = JsonSerializer.Deserialize<Dictionary<string, string>>(output.ToArray());
            if (translations is null || translations.Count == 0 ||
                translations.Any(pair => pair.Key.Length == 0 || string.IsNullOrWhiteSpace(pair.Value)))
                throw new InvalidDataException("译文包里没有有效译文。");
            return translations;
        }

        using var rows = ReadCsv(bytes).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("空白 CSV。");
        var fields = rows.Current.Select(s => s.Trim().ToLowerInvariant()).ToArray();
        var keyIndex = Array.IndexOf(fields, "key");
        var target = Array.IndexOf(fields, "zh");
        if (target < 0) target = Array.IndexOf(fields, "target");
        if (keyIndex < 0 || target < 0)
            throw new InvalidDataException("CSV 需要 key 和 zh（或 target）列。");
        var result = new Dictionary<string, string>();
        while (rows.MoveNext())
        {
            var row = rows.Current;
            if (row.Length <= Math.Max(keyIndex, target))
                throw new InvalidDataException("CSV 数据列不完整，请检查引号与分隔符。");
            var key = row[keyIndex].Trim();
            if (string.IsNullOrWhiteSpace(row[target])) continue;
            if (key.Length == 0 || !result.TryAdd(key, row[target]))
                throw new InvalidDataException($"CSV 键名为空或重复：{key}");
        }
        if (result.Count == 0)
            throw new InvalidDataException("CSV 里没有有效译文。");
        return result;
    }

    // Read characters, not physical lines. Quoted descriptions contain blank lines,
    // literal commas and doubled quotes. Preserve CR/LF exactly as in the signed pack.
    private static IEnumerable<string[]> ReadCsv(byte[] bytes)
    {
        using var input = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
        var fields = new List<string>();
        var field = new StringBuilder();
        while (input.Peek() >= 0)
        {
            fields.Clear();
            int next;
            do
            {
                if (fields.Count >= 1024) throw new InvalidDataException("CSV 列数过多。");
                field.Clear();
                if (input.Peek() == '"')
                {
                    input.Read();
                    while (true)
                    {
                        next = input.Read();
                        if (next < 0) throw new InvalidDataException("CSV 引号未闭合。");
                        if (next == '"')
                        {
                            if (input.Peek() != '"') break;
                            input.Read();
                        }
                        field.Append((char)next);
                    }
                    while (input.Peek() is ' ' or '\t') input.Read();
                    next = input.Read();
                    if (next is not (-1 or ',' or '\r' or '\n'))
                        throw new InvalidDataException("CSV 引号后存在多余字符。");
                }
                else
                {
                    while ((next = input.Read()) is not (-1 or ',' or '\r' or '\n'))
                        field.Append((char)next);
                }
                fields.Add(field.ToString());
            } while (next == ',');
            if (next == '\r' && input.Peek() == '\n') input.Read();
            if (fields.Count != 1 || !string.IsNullOrWhiteSpace(fields[0]))
                yield return fields.ToArray();
        }
    }
}
