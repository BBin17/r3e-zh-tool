using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace R3eZh;

public static class TranslationFormat
{
    public const string PackName = "zh-translations.r3ezh";
    public const string PublicKey = "release-signing.pub";
    public static ReadOnlySpan<byte> PackHeader => "R3E-ZH\x01"u8;
    public const int MaxTranslation = 16 * 1024 * 1024;

    public static void Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey.Length != 32 || signature.Length != 64)
            throw new InvalidDataException("缺少发布公钥或签名格式无效。");
        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
        verifier.BlockUpdate(message, 0, message.Length);
        if (!verifier.VerifySignature(signature))
            throw new InvalidDataException("发布签名验证失败。");
    }

    public static Dictionary<string, string> ParsePack(byte[] bytes, byte[] publicKey)
    {
        if (bytes.Length > MaxTranslation) throw new InvalidDataException("译文包过大。");
        if (bytes.Length <= PackHeader.Length + 64 || !bytes.AsSpan().StartsWith(PackHeader))
            throw new InvalidDataException("译文包格式无效。");
        Verify(publicKey, bytes[..^64], bytes[^64..]);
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

    public static Dictionary<string, string> ParseCsv(byte[] bytes, bool release = false)
    {
        if (bytes.Length > MaxTranslation) throw new InvalidDataException("CSV 过大。");
        using var rows = ReadCsv(bytes, release).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("空白 CSV。");
        if (release && !rows.Current.SequenceEqual(["key", "zh"]))
            throw new InvalidDataException("发布用 CSV 需要且仅允许 key,zh 两列。");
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
            if (release && row.Length != 2) throw new InvalidDataException("发布用 CSV 每条记录必须包含两列。");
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
    internal static IEnumerable<string[]> ReadCsv(byte[] bytes, bool release = false)
    {
        using var input = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(release, true), !release);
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
                    {
                        if (release && next == '"') throw new InvalidDataException("CSV 字段含未转义的引号。");
                        field.Append((char)next);
                    }
                }
                fields.Add(field.ToString());
            } while (next == ',');
            if (next == '\r' && input.Peek() == '\n') input.Read();
            if (release || fields.Count != 1 || !string.IsNullOrWhiteSpace(fields[0]))
                yield return fields.ToArray();
        }
    }
}
