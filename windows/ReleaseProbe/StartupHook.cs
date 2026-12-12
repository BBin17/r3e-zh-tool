using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

// This hook runs only inside the freshly published EXE, before WPF starts.
// It deliberately references no project assembly: inspect the shipped code and resources.
public static class StartupHook
{
    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.NonPublic;

    public static void Initialize()
    {
        try { Verify(); }
        catch (Exception ex)
        {
            File.WriteAllText(Get("REPORT") + ".error", ex.ToString());
            Environment.Exit(1);
        }
        Environment.Exit(0);
    }

    private static string Get(string name) => Environment.GetEnvironmentVariable("R3E_PROBE_" + name)
        ?? throw new InvalidOperationException(name);

    private static string Digest(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    private static void Verify()
    {
        var app = Assembly.GetEntryAssembly()!;
        var version = app.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        var install = app.GetType("R3eZh.Installation", true)!;
        var official = (bool)install.GetProperty("Official", Internal)!.GetValue(null)!;
        var legacyPythonUpgrade = app.GetType("R3eZh.Updater", true)!.GetMethod("ApplyLegacyHelper", Internal) is not null;
        if (!official || version != Get("VERSION") || legacyPythonUpgrade != bool.Parse(Get("LEGACY")))
            throw new InvalidDataException("Release identity or legacy compatibility does not match the build.");
        var root = Get("ROOT");
        var pack = Get("PACK");

        string Compare(string file)
        {
            var name = Path.GetFileName(file);
            using var embedded = app.GetManifestResourceStream(name) ?? throw new InvalidDataException(name);
            using var input = File.OpenRead(file);
            var hash = Digest(embedded);
            return hash == Digest(input) ? hash : throw new InvalidDataException($"Resource mismatch: {name}");
        }

        var publicKeySha256 = Compare(Path.Combine(pack, "release-signing.pub"));
        var packSha256 = Compare(Path.Combine(pack, "zh-translations.r3ezh"));
        var mirror = Path.Combine(pack, "update-mirror.txt");
        if (File.Exists(mirror)) Compare(mirror);
        else if (app.GetManifestResourceNames().Contains("update-mirror.txt"))
            throw new InvalidDataException("Unexpected embedded mirror.");
        if (app.GetManifestResourceNames().Contains("zh-translations.csv"))
            throw new InvalidDataException("Unexpected unsigned CSV in official build.");
        Compare(Path.Combine(root, "windows", "R3eZh", "HudTranslations.json"));
        Compare(Path.Combine(root, "windows", "R3eZh", "DashboardTranslations.json"));
        foreach (var file in Directory.GetFiles(Path.Combine(root, "rr_menu", "assets"), "*-zh.*"))
            Compare(file);
        app.GetType("R3eZh.MenuLocalization", true)!.GetMethod("Scripts", Internal)!.Invoke(null, null);
        var parse = app.GetType("R3eZh.Assets", true)!.GetMethod("ParseTranslations", Internal)!;
        var read = app.GetType("R3eZh.Assets", true)!.GetMethod("Read", Internal)!;
        var bytes = (byte[])read.Invoke(null, ["zh-translations.r3ezh"])!;
        var table = (IDictionary)parse.Invoke(null, [bytes, true])!;
        var source = (IDictionary)parse.Invoke(null, [File.ReadAllBytes(Path.Combine(root, "translations", "zh-translations.csv")), false])!;
        if (source.Count != table.Count || source.Keys.Cast<string>().Any(k => !Equals(table[k], source[k])))
            throw new InvalidDataException("Signed translations differ from the source CSV.");
        using var exe = File.OpenRead(Environment.ProcessPath!);
        File.WriteAllBytes(Get("REPORT"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            version, official, legacyPythonUpgrade, translations = table.Count, sha256 = Digest(exe),
            publicKeySha256, packSha256
        }));
    }
}
