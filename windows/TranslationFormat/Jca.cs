using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace R3eZh;

internal sealed class JcaCipher
{
    private readonly uint[] p;
    private readonly uint[][] s;
    private static readonly Lazy<JcaCipher> Instance = new(() => new());
    private const uint Magic = 0xFFFFB10F;
    private const int MaxPlain = 128 * 1024 * 1024;

    private JcaCipher()
    {
        using var source = typeof(JcaCipher).Assembly.GetManifestResourceStream("blowfish_tables.json")
            ?? throw new InvalidDataException("缺少内置 JCA 数据表。");
        using var json = JsonDocument.Parse(source);
        p = json.RootElement.GetProperty("p").EnumerateArray().Select(n => n.GetUInt32()).ToArray();
        s = json.RootElement.GetProperty("sbox")[1].EnumerateArray()
            .Select(n => n.GetUInt32()).Chunk(256).ToArray();
        var key = Convert.FromHexString("5F67B337A2769A3413AC28D0926E3290F755FE4A");
        for (int i = 0, position = 0; i < p.Length; i++)
        {
            uint word = 0;
            for (var b = 0; b < 4; b++)
                word = (word << 8) | key[position++ % key.Length];
            p[i] ^= word;
        }
        uint left = 0, right = 0;
        foreach (var box in new[] { p }.Concat(s))
        {
            for (var i = 0; i < box.Length; i += 2)
            {
                (left, right) = Transform(left, right, false);
                (box[i], box[i + 1]) = (left, right);
            }
        }
    }

    private uint F(uint value) => unchecked(
        ((s[0][value >> 24] + s[1][(value >> 16) & 255]) ^ s[2][(value >> 8) & 255])
        + s[3][value & 255]);

    private (uint, uint) Transform(uint l, uint r, bool decrypt)
    {
        var start = decrypt ? 17 : 0;
        var step = decrypt ? -1 : 1;
        for (var i = 0; i < 16; i++)
        {
            l ^= p[start + i * step];
            r ^= F(l);
            (l, r) = (r, l);
        }
        return (r ^ p[start + 17 * step], l ^ p[start + 16 * step]);
    }

    private void Transform(Span<byte> data, bool decrypt)
    {
        for (var offset = 0; offset < data.Length; offset += 8)
        {
            var block = data.Slice(offset, 8);
            var (left, right) = Transform(BinaryPrimitives.ReadUInt32LittleEndian(block),
                BinaryPrimitives.ReadUInt32LittleEndian(block[4..]), decrypt);
            BinaryPrimitives.WriteUInt32LittleEndian(block, left);
            BinaryPrimitives.WriteUInt32LittleEndian(block[4..], right);
        }
    }

    internal static (uint Version, byte[] Plain) Decode(byte[] source)
    {
        if (source.Length < 16 || (source.Length - 16) % 8 != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(source) != Magic)
            throw new InvalidDataException("Localization.jca 格式无效。");
        var version = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(4));
        var length = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(8));
        var compressed = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12));
        var body = source[16..];
        if (length > MaxPlain || compressed > body.Length || (compressed == 0 && length > body.Length))
            throw new InvalidDataException("Localization.jca 数据长度无效。");
        Instance.Value.Transform(body, true);
        var plain = new byte[length];
        if (compressed == 0)
            body.AsSpan(0, (int)length).CopyTo(plain);
        else
        {
            using var stream = new ZLibStream(new MemoryStream(body, 0, (int)compressed), CompressionMode.Decompress);
            stream.ReadExactly(plain);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Localization.jca 解压长度与文件头不符。");
        }
        for (var i = 0; i < plain.Length; i++)
            plain[i] ^= 0xEB;
        return (version, plain);
    }

    internal static byte[] Encode(uint version, byte[] plain)
    {
        var result = new byte[16 + ((plain.Length + 7) & ~7)];
        BinaryPrimitives.WriteUInt32LittleEndian(result, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), version);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), plain.Length);
        for (var i = 0; i < plain.Length; i++)
            result[i + 16] = (byte)(plain[i] ^ 0xEB);
        Instance.Value.Transform(result.AsSpan(16), false);
        return result;
    }
}

internal sealed record Localization(byte[] Prologue, List<Localization.Section> Sections)
{
    internal sealed record Section(string Language, List<(string Key, string Value)> Pairs);
    internal static readonly string[] TargetLanguages = ["en_GB", "es_ES"];
    private const string Anchor = "$Menu_Breadcrumb_Navigation";
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);
    private static readonly string[] Languages = ["de_DE", "en_GB", "es_ES", "fr_FR", "it_IT"];
    private static readonly string[] Fingerprints = ["Dein aktuelles Level", "Your current level", "Tu nivel actual",
        "Votre niveau actuel", "Il tuo livello attuale"];

    internal static Localization Read(byte[] plain)
    {
        var marker = Utf16.GetBytes(Anchor);
        for (var offset = 4; offset <= plain.Length - marker.Length;)
        {
            var found = plain.AsSpan(offset).IndexOf(marker);
            if (found < 0) break;
            var start = offset + found - 4;
            offset += found + 1;
            if (BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(start)) != Anchor.Length)
                continue;
            try
            {
                var records = ReadRecords(plain.AsSpan(start));
                var starts = records.Select((value, index) => (value, index))
                    .Where(item => item.value == Anchor).Select(item => item.index).ToList();
                if (starts.Count != Languages.Length)
                    continue;
                starts.Add(records.Count);
                if (Enumerable.Range(0, Languages.Length).Any(i => (starts[i + 1] - starts[i]) % 2 != 0))
                    continue;
                var sections = new List<Section>();
                for (var i = 0; i < Languages.Length; i++)
                {
                    var pairs = new List<(string Key, string Value)>();
                    for (var j = starts[i]; j + 1 < starts[i + 1]; j += 2)
                        pairs.Add((records[j], records[j + 1]));
                    var fingerprint = pairs.Find(item => item.Key == "$YourCurrentLevel").Value;
                    var language = Array.IndexOf(Fingerprints, fingerprint);
                    sections.Add(new Section(Languages[language < 0 ? i : language], pairs));
                }
                if (sections.Select(s => s.Language).Distinct().Count() == Languages.Length)
                    return new Localization(plain[..start], sections);
            }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException) { }
        }
        throw new InvalidDataException("找不到完整的 Localization 语言表。");
    }

    private static List<string> ReadRecords(ReadOnlySpan<byte> data)
    {
        var records = new List<string>();
        while (!data.IsEmpty)
        {
            if (data.Length < 4)
                throw new InvalidDataException();
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data);
            data = data[4..];
            if (size > data.Length / 2)
                throw new InvalidDataException();
            var byteCount = (int)size * 2;
            records.Add(Utf16.GetString(data[..byteCount]));
            data = data[byteCount..];
        }
        return records;
    }

    internal byte[] Rebuild()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Prologue);
        foreach (var section in Sections)
        foreach (var pair in section.Pairs)
        {
            Write(pair.Key);
            Write(pair.Value);
        }
        return stream.ToArray();

        void Write(string text)
        {
            writer.Write(text.Length);
            writer.Write(Utf16.GetBytes(text));
        }
    }
}
