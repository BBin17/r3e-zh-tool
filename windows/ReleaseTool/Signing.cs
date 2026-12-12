using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Asn1.EdEC;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace R3eZh.Release;

internal static class Signing
{
    internal const string App = ReleaseManifest.ProgramName, Setup = ReleaseManifest.InstallerName, Marker = ReleaseManifest.MarkerName;
    internal const string Sums = ReleaseManifest.Checksums, Signature = ReleaseManifest.Signature;

    private static FileStream CreatePrivateFile(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            using var identity = WindowsIdentity.GetCurrent();
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                4096, FileOptions.None, acl);
        }
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Directory.CreateDirectory(directory, owner | UnixFileMode.UserExecute);
        return new FileStream(path, new FileStreamOptions {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = owner
        });
    }

    internal static void InitKey(string path)
    {
        var key = new Ed25519PrivateKeyParameters(new SecureRandom());
        // RFC 8410 PKCS#8 v1, without the optional public key.
        var info = new PrivateKeyInfo(new AlgorithmIdentifier(EdECObjectIdentifiers.id_Ed25519),
            new DerOctetString(key.GetEncoded()));
        using var file = CreatePrivateFile(path);
        using var writer = new StreamWriter(file);
        writer.WriteLine(PemEncoding.WriteString("PRIVATE KEY", info.GetDerEncoded()));
    }

    internal static Ed25519PrivateKeyParameters LoadKey(string path)
    {
        var text = File.ReadAllText(path).Trim();
        if (!PemEncoding.TryFind(text, out var fields) || fields.Location.GetOffsetAndLength(text.Length).Length != text.Length ||
            text[fields.Label] != "PRIVATE KEY" ||
            PrivateKeyFactory.CreateKey(Convert.FromBase64String(text[fields.Base64Data])) is not Ed25519PrivateKeyParameters key)
            throw new InvalidDataException("需要未加密的 Ed25519 PKCS#8 PEM 私钥。");
        return key;
    }

    private static byte[] Sign(Ed25519PrivateKeyParameters key, byte[] data)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }

    private static void Save(string directory, string name, byte[] data)
    {
        var path = Path.Combine(directory, name);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) output.Write(data);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal static void Pack(Ed25519PrivateKeyParameters key, string source, string folder)
    {
        var rows = TranslationFormat.ParseCsv(File.ReadAllBytes(source), release: true);
        using var buffer = new MemoryStream();
        buffer.Write(TranslationFormat.PackHeader);
        using (var zip = new ZLibStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(zip, rows, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        byte[] data = buffer.ToArray();
        byte[] pack = [.. data, .. Sign(key, data)];
        var publicKey = key.GeneratePublicKey().GetEncoded();
        var parsed = TranslationFormat.ParsePack(pack, publicKey);
        if (!parsed.SequenceEqual(rows)) throw new InvalidDataException("打包前后的译文不一致。");
        Directory.CreateDirectory(folder);
        Save(folder, TranslationFormat.PackName, pack);
        Save(folder, TranslationFormat.PublicKey, publicKey);
    }

    internal sealed record Receipt(string Version, bool Official, bool LegacyPythonUpgrade, int Translations,
        string Sha256, string SetupSha256, string PublicKeySha256, string PackSha256);

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string CheckArtifact(string path, string expected)
    {
        using var input = File.OpenRead(path);
        var actual = Convert.ToHexStringLower(SHA256.HashData(input));
        if (input.Length == 0 || actual != expected) throw new InvalidDataException($"文件与验证回执不符：{path}");
        return actual;
    }

    internal static void Manifest(Ed25519PrivateKeyParameters key, string folder, string tag, string verification, string packDir)
    {
        var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllText(verification), new JsonSerializerOptions {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false
        });
        if (receipt is not { Official: true } || !Regex.IsMatch(tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
            tag[1..] != receipt.Version)
            throw new InvalidDataException("需要与标签一致的 Windows 正式版验证回执。");

        var publicKey = File.ReadAllBytes(Path.Combine(packDir, TranslationFormat.PublicKey));
        if (Hash(publicKey) != receipt.PublicKeySha256 || !publicKey.SequenceEqual(key.GeneratePublicKey().GetEncoded()))
            throw new InvalidDataException("签名私钥、公钥文件和程序内置公钥不匹配。");
        var pack = File.ReadAllBytes(Path.Combine(packDir, TranslationFormat.PackName));
        if (Hash(pack) != receipt.PackSha256 || TranslationFormat.ParsePack(pack, publicKey).Count != receipt.Translations)
            throw new InvalidDataException("译文包与验证回执不符。");

        var appHash = CheckArtifact(Path.Combine(folder, App), receipt.Sha256);
        var setupHash = CheckArtifact(Path.Combine(folder, Setup), receipt.SetupSha256);
        var text = ReleaseManifest.Header(tag) + $"{appHash}  {App}\n{setupHash}  {Setup}\n";
        var marker = Path.Combine(folder, Marker);
        if (receipt.LegacyPythonUpgrade)
        {
            var bytes = File.ReadAllBytes(marker);
            if (!bytes.AsSpan().SequenceEqual(ReleaseManifest.Marker)) throw new InvalidDataException("兼容 CSV 内容错误。");
            text += $"{Hash(bytes)}  {Marker}\n";
        }
        else if (Path.Exists(marker)) throw new InvalidDataException("验证回执不允许兼容 CSV。");

        byte[] sums = Encoding.ASCII.GetBytes(text);
        var payload = ReleaseManifest.SignedMessage(sums);
        var signature = Sign(key, payload);
        if (ReleaseManifest.Verify(tag, sums, signature, publicKey) != appHash)
            throw new InvalidDataException("发布清单程序哈希不匹配。");
        Save(folder, Sums, sums);
        Save(folder, Signature, signature);
    }
}
