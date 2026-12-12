using System.Reflection;
using System.Security.Cryptography;

// The helper inherits this hook and passes it to the program it relaunches.
// Only the helper is allowed to continue into the app's command-line handler.
public static class StartupHook
{
    private const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Static;

    public static void Initialize()
    {
        var root = Environment.GetEnvironmentVariable("R3E_UPGRADE_CASE")!;
        try
        {
            var exe = Environment.ProcessPath!;
            var helper = Path.Combine(root, "helper.exe");
            var target = Path.Combine(root, "app", "R3E-ZH-Tool.exe");
            var app = Assembly.GetEntryAssembly()!;
            var installation = app.GetType("R3eZh.Installation", true)!;
            var updater = app.GetType("R3eZh.Updater", true)!;
            var version = (string)installation.GetProperty("Version", Internal)!.GetValue(null)!;
            var tag = "v" + version;
            if (!(bool)installation.GetProperty("Official", Internal)!.GetValue(null)! ||
                tag != Environment.GetEnvironmentVariable("R3E_UPGRADE_TAG") ||
                updater.GetMethod("ApplyLegacyHelper", Internal) is null)
                throw new InvalidDataException("Expected an official build within the legacy upgrade window.");

            var hash = (string)updater.GetMethod("VerifyManifest", Internal)!.Invoke(null,
                [tag, File.ReadAllBytes(Path.Combine(root, "SHA256SUMS.txt")),
                    File.ReadAllBytes(Path.Combine(root, "SHA256SUMS.sig"))])!;
            using var stream = File.OpenRead(exe);
            if (Convert.ToHexStringLower(SHA256.HashData(stream)) != hash)
                throw new InvalidDataException("Running executable does not match the signed manifest.");

            var args = Environment.GetCommandLineArgs();
            if (exe.Equals(helper, StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length != 6 || args[1] is not ("--native-update" or "--update-helper") ||
                    !args[3].Equals(target, StringComparison.OrdinalIgnoreCase) ||
                    !Path.GetFullPath(args[4]).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unexpected helper arguments.");
                return;
            }

            if (!exe.Equals(target, StringComparison.OrdinalIgnoreCase) || args.Length != 1)
                throw new InvalidDataException("Unexpected relaunch path or arguments.");
            File.WriteAllText(Path.Combine(root, "restarted.tmp"), Environment.ProcessId.ToString());
            File.Move(Path.Combine(root, "restarted.tmp"), Path.Combine(root, "restarted"));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(root, "error.txt"), ex.ToString());
            Environment.Exit(1);
        }
        Environment.Exit(0);
    }
}
