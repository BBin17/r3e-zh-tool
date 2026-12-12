using System.Text;
using System.Text.RegularExpressions;

namespace R3eZh;

public static class ReleaseManifest
{
    public const string ProgramName = "R3E-ZH-Tool.exe";
    public const string InstallerName = "R3E-ZH-Tool-Setup.exe";
    public const string MarkerName = "zh-translations.csv";
    public const string Checksums = "SHA256SUMS.txt";
    public const string Signature = "SHA256SUMS.sig";
    public static ReadOnlySpan<byte> Marker => "key,zh\n"u8;
    public static string Header(string tag) => $"# R3E release {tag}\n";
    public static byte[] SignedMessage(byte[] sums) => [.. "R3E release manifest\0"u8, .. sums];

    public static string Verify(string tag, byte[] sums, byte[] signature, byte[] publicKey)
    {
        TranslationFormat.Verify(publicKey, SignedMessage(sums), signature);
        if (!sums.AsSpan().StartsWith(Encoding.ASCII.GetBytes(Header(tag))))
            throw new InvalidDataException("签名清单与版本标签不一致。");
        var hashes = Encoding.ASCII.GetString(sums).Split('\n').Skip(1)
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length == 2 && fields[1] == ProgramName).Select(fields => fields[0]).ToArray();
        return hashes.Length == 1 && Regex.IsMatch(hashes[0], @"\A[a-f0-9]{64}\z") ? hashes[0] :
            throw new InvalidDataException("签名清单中的程序校验值无效。");
    }
}
