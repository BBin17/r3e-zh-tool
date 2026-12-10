using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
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

        using var reader = new TextFieldParser(new MemoryStream(bytes), new UTF8Encoding(false, true), true)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        reader.SetDelimiters(",");
        var fields = (reader.ReadFields() ?? []).Select(s => s.Trim().ToLowerInvariant()).ToArray();
        var keyIndex = Array.IndexOf(fields, "key");
        var target = Array.IndexOf(fields, "zh");
        if (target < 0) target = Array.IndexOf(fields, "target");
        if (keyIndex < 0 || target < 0)
            throw new InvalidDataException("CSV 需要 key 和 zh（或 target）列。");
        var result = new Dictionary<string, string>();
        while (reader.ReadFields() is { } row)
        {
            if (row.Length > Math.Max(keyIndex, target) && !string.IsNullOrWhiteSpace(row[keyIndex]) &&
                !string.IsNullOrWhiteSpace(row[target]))
                result[row[keyIndex].Trim()] = row[target];
        }
        if (result.Count == 0)
            throw new InvalidDataException("CSV 里没有有效译文。");
        return result;
    }
}
