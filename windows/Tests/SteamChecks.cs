using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace R3eZh;

internal static class SteamChecks
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("r3e-steam-").FullName;
        try { CheckRestore(root); }
        finally { Directory.Delete(root, true); }
    }

    private static void CheckRestore(string root)
    {
        var apps = Path.Combine(root, "steamapps");
        var game = Path.Combine(apps, "common", "RaceRoom test");
        var cache = Directory.CreateDirectory(Path.Combine(root, "depotcache")).FullName;
        var acf = Path.Combine(apps, "appmanifest_211500.acf");
        var depot = Path.Combine(cache, "9001_123456789123456789.manifest");
        var text = new BaseLocalization(game);
        Directory.CreateDirectory(text.BackupPath);
        var record = Path.Combine(text.BackupPath, "manifest.json");
        var backup = Path.Combine(text.BackupPath, "source.jca");

        void Acf(int flags = 4, string extra = "") => File.WriteAllText(acf, $$"""
            "AppState" {
                "appid" "211500" "installdir" "RaceRoom test" "buildid" "200" "StateFlags" "{{flags}}"
                "InstalledDepots" { "9001" { "manifest" "123456789123456789" } {{extra}} }
            }
            """);
        static byte[] Sample(string value) => JcaCipher.Encode(2, new Localization([],
            new[] { "de_DE", "en_GB", "es_ES", "fr_FR", "it_IT" }.Select(language =>
                new Localization.Section(language, [("$Menu_Breadcrumb_Navigation", value)])).ToList()).Rebuild());
        var original = Sample("base");
        var patched = Sample("汉化");
        var hash = FileOps.Hash(original);
        var output = FileOps.Hash(patched);
        void Record(object install) => File.WriteAllBytes(record, JsonSerializer.SerializeToUtf8Bytes(new
        {
            backups = new[] { new { file = "source.jca", sha256 = hash } }, installs = new[] { install }
        }));
        Record(new { build = "100", backup_sha256 = hash, output_sha256 = output });
        File.WriteAllBytes(backup, original);
        File.WriteAllBytes(text.FilePath, patched);
        Acf();

        // Missing cache tests must never fall back to the user's Steam libraries.
        Steam.Fingerprint? Read() => Steam.OfficialFile(game, "200", []);
        void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Steam: " + message);
            Console.WriteLine("PASS Steam " + message);
        }
        Check(Read() is null, "missing depot");
        var valid = Depot(original);
        foreach (var invalid in new[] { valid[..^1], Depot(original, id: 9002), Depot(original, encrypted: true),
                     Depot(original, duplicate: true), Depot(original, path: "Other/Localization.jca") })
        {
            File.WriteAllBytes(depot, invalid);
            if (Read() is not null) throw new Exception("Accepted invalid depot");
        }
        File.WriteAllBytes(depot, valid);
        var fingerprint = Read();
        Check(fingerprint?.Matches(original) == true && Steam.OfficialFile(game, "100", []) is null &&
            text.Inspect().CanRestore, "valid depot required across builds");
        File.WriteAllBytes(Path.Combine(cache, "9002_123456789123456789.manifest"), Depot(original, id: 9002));
        Acf(extra: "\"9002\" { \"manifest\" \"123456789123456789\" }");
        Check(Read() is null, "duplicate file across depots");
        Acf(extra: "\"9001\" { \"manifest\" \"123456789123456789\" }");
        Check(Read() is null, "duplicate ACF key");

        // All remaining cases have a local cache, so the lazy registry fallback is never enumerated.
        void Refused(string message)
        {
            var before = FileOps.HashFile(text.FilePath);
            if (text.Inspect().CanRestore) throw new Exception(message);
            if (!OperatingSystem.IsMacOS())
            {
                try { text.Restore(); throw new Exception(message); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("Steam 验证")) { }
            }
            Check(FileOps.HashFile(text.FilePath) == before &&
                !Directory.EnumerateFiles(Path.GetDirectoryName(text.FilePath)!, "*.tmp").Any(), message);
        }
        Acf(flags: 260);
        Refused("update in progress protects current file");
        Acf();
        File.AppendAllText(acf, "\n// changed during staging");
        Check(Read() is { } changed && changed != fingerprint && changed.Matches(original),
            "changed app manifest invalidates staged fingerprint");
        File.WriteAllBytes(depot, Depot(Sample("edit")));
        Refused("same size with changed official hash");
        File.WriteAllBytes(depot, valid);
        File.WriteAllBytes(text.FilePath, Sample("第三方"));
        Refused("unknown current localization");
        File.WriteAllBytes(text.FilePath, patched);
        File.WriteAllBytes(backup, Sample("edit"));
        File.WriteAllBytes(depot, Depot(Sample("edit")));
        Refused("official hash cannot override a damaged backup");

        File.WriteAllBytes(backup, original);
        File.WriteAllBytes(depot, valid);
        foreach (var legacy in new[] { false, true })
        {
            if (legacy) Record(new { output_sha256 = output });
            File.WriteAllBytes(text.FilePath, patched);
            Check(text.Inspect().CanRestore, legacy ? "legacy installation record" : "cross-build recovery");
            if (OperatingSystem.IsMacOS()) continue;
            text.Restore();
            Check(FileOps.HashFile(text.FilePath) == hash && !text.Inspect().CanRestore, "exact restored bytes");
        }
    }

    // BinaryWriter's 7-bit encoding matches unsigned protobuf varints for these positive values.
    private static byte[] Depot(byte[] contents, int id = 9001, bool encrypted = false, bool duplicate = false,
        string path = @"GAME\GAMEDATA\GENERAL\LOCALIZATION.JCA")
    {
        static byte[] Encode(Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8);
            write(writer);
            return stream.ToArray();
        }
        var entry = Encode(w =>
        {
            w.Write((byte)10); w.Write(path + '\0');
            w.Write((byte)16); w.Write7BitEncodedInt(contents.Length);
            w.Write((byte)42); w.Write((byte)20); w.Write(SHA1.HashData(contents));
        });
        var mapping = Encode(w => { w.Write((byte)10); w.Write7BitEncodedInt(entry.Length); w.Write(entry); });
        var metadata = Encode(w =>
        {
            w.Write((byte)8); w.Write7BitEncodedInt(id);
            w.Write((byte)16); w.Write7BitEncodedInt64(123456789123456789);
            w.Write((byte)32); w.Write(encrypted);
        });
        return Encode(w =>
        {
            void Section(uint magic, byte[] data) { w.Write(magic); w.Write(data.Length); w.Write(data); }
            Section(0x71F617D0, duplicate ? [.. mapping, .. mapping] : mapping);
            Section(0x1F4812BE, metadata);
            Section(0x1B81B817, []);
            w.Write(0x32C415AB);
        });
    }
}
