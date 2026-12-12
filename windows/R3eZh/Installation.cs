using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace R3eZh;

internal static class Installation
{
    internal const string AppName = "R3E 汉化工具";
    internal const string ExeName = ReleaseManifest.ProgramName;
    private const string StableId = "R3E-ZH-Tool";
    private const string PreviewId = "R3E-ZH-Tool-Native-Preview";
    private const string RegistryFolder = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    internal static bool Official { get; } = typeof(Installation).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(attribute => attribute is { Key: "R3eZhOfficial", Value: "true" });
    internal static string Name => Official ? AppName : $"{AppName}（WPF 预览）";
    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
    private static string Id => Official ? StableId : PreviewId;
    private static string DefaultFolder => Path.Combine(Programs, Id);
    private const string UninstallerName = "R3E-ZH-Tool-Uninstall.exe";
    internal static string Folder
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string path && NormalizeDestination(path) is { } folder
                ? folder : DefaultFolder;
        }
    }

    internal static string? ExistingFolder
    {
        get
        {
            var folder = Folder;
            return File.Exists(Path.Combine(folder, ExeName)) ? folder : null;
        }
    }
    internal static string Executable => Path.Combine(Folder, ExeName);
    internal static string Version { get; } = typeof(Installation).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    internal static string Current => Environment.ProcessPath!;
    internal static bool IsInstalled => Current.Equals(Executable, StringComparison.OrdinalIgnoreCase);
    private static string Preference => Path.Combine(Folder, "translation-file.txt");
    private static string LaunchPreference => Path.Combine(Folder, "launch-mode.txt");
    private static string Records => Path.Combine(Folder, "localized-games");
    internal static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk");
    private static string StartLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    private static string UninstallKey => $@"{RegistryFolder}\{Id}";
    private static string Uninstaller => Path.Combine(Folder, UninstallerName);

    internal static string? ReadPreference()
    {
        var file = File.Exists(Preference) ? Preference : Path.Combine(Programs, StableId, "translation-file.txt");
        if (!File.Exists(file)) return null;
        var path = File.ReadAllText(file).Trim();
        return Path.IsPathFullyQualified(path) && Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".r3ezh" &&
            File.Exists(path) ? path : null;
    }

    internal static void SetPreference(string? path)
    {
        Directory.CreateDirectory(Folder);
        FileOps.Write(Preference, Encoding.UTF8.GetBytes(path ?? string.Empty));
    }

    internal static Steam.LaunchMode ReadLaunchMode()
    {
        if (!File.Exists(LaunchPreference)) return Steam.LaunchMode.SteamDefault;
        var name = File.ReadAllText(LaunchPreference).Trim();
        return Enum.TryParse<Steam.LaunchMode>(name, out var mode) && Enum.IsDefined(mode)
            ? mode : Steam.LaunchMode.SteamDefault;
    }

    internal static void SetLaunchMode(Steam.LaunchMode mode)
    {
        Directory.CreateDirectory(Folder);
        FileOps.Write(LaunchPreference, Encoding.UTF8.GetBytes(mode.ToString()));
    }

    internal static void RememberGame(string game)
    {
        Directory.CreateDirectory(Records);
        var path = Path.Combine(Records, FileOps.Hash(Encoding.UTF8.GetBytes(game.ToLowerInvariant())) + ".txt");
        FileOps.Write(path, Encoding.UTF8.GetBytes(game));
    }

    internal static void Shortcut(string link, string exe)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(link);
            try
            {
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
                shortcut.IconLocation = exe + ",0";
                shortcut.Save();
            }
            finally { Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    // A previous WPF updater registers the new executable using the helper's old version.
    // Repair only the version of an existing entry for this exact installed executable.
    internal static void RefreshInstalledVersion()
    {
        if (!IsInstalled) return;
        using (var entry = Registry.CurrentUser.OpenSubKey(UninstallKey))
            if (entry is null || entry.GetValue("DisplayVersion") as string == Version) return;
        using var writable = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true);
        writable?.SetValue("DisplayVersion", Version);
    }

    internal static void Register(string exe)
    {
        if (exe.Equals(Executable, StringComparison.OrdinalIgnoreCase))
            RegisterInFolder(exe, Folder);
    }

    private static void RegisterInFolder(string exe, string folder)
    {
        var uninstaller = FileOps.Direct(Path.Combine(folder, UninstallerName));
        using (var source = File.OpenRead(exe))
            FileOps.Write(uninstaller, source);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", Name);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "BBin17");
        key.SetValue("DisplayIcon", $"\"{exe}\",0");
        key.SetValue("InstallLocation", folder);
        key.SetValue("UninstallString", $"\"{uninstaller}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    internal static string? NormalizeDestination(string path)
    {
        path = path.Trim().Replace('/', '\\');
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(3).Contains(':') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return null;
        try
        {
            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (string.Equals(fullPath, Path.GetPathRoot(fullPath), StringComparison.OrdinalIgnoreCase))
                return null;
            return fullPath;
        }
        catch (ArgumentException) { return null; }
        catch (PathTooLongException) { return null; }
    }

    internal static string Install(string folder)
    {
        using var operation = Lock();
        folder = NormalizeDestination(folder) ?? throw new IOException("请输入有效的本地安装目录。");
        var existing = ExistingFolder;
        if (existing is not null && !folder.Equals(existing, StringComparison.OrdinalIgnoreCase))
            throw new IOException("已检测到安装，请使用原目录继续。");
        FileOps.Direct(folder);
        var exe = FileOps.Direct(Path.Combine(folder, ExeName));
        if (exe.Equals(Current, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请使用安装程序更新此目录。");
        var isExisting = existing is not null;
        var isDefault = folder.Equals(DefaultFolder, StringComparison.OrdinalIgnoreCase);
        if (!isExisting && !isDefault && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException("请选择空文件夹，或输入一个新目录。");
        RequireToolClosed();
        Directory.CreateDirectory(folder);
        using (var source = File.OpenRead(Current))
            FileOps.Write(exe, source, RequireToolClosed, overwrite: isExisting);
        RegisterInFolder(exe, folder);
        RefreshShortcuts(exe);
        return exe;
    }

    internal static Mutex Lock()
    {
        var handle = new Mutex(true, $@"Local\R3eZhInstaller-{Id}", out var created);
        if (created) return handle;
        handle.Dispose();
        throw new InvalidOperationException("安装、更新或卸载正在进行，请稍后重试。");
    }

    internal static void RefreshShortcuts(string exe)
    {
        Shortcut(StartLink, exe);
        Shortcut(DesktopLink, exe);
    }

    private static void RequireToolClosed()
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName));
        try
        {
            foreach (var process in processes)
            {
                if (process.Id == Environment.ProcessId) continue;
                try
                {
                    if (process.MainModule?.FileName.Equals(Executable, StringComparison.OrdinalIgnoreCase) == true)
                        throw new IOException("请先退出正在运行的 R3E 汉化工具。");
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    throw new IOException("无法确认 R3E 汉化工具是否已退出。", ex);
                }
            }
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    internal static void Launch(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(program)! };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("无法打开程序。");
    }

    private static IEnumerable<string> GamesForUninstall()
    {
        var games = Official ? Steam.FindGames().ToHashSet(StringComparer.OrdinalIgnoreCase) :
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = Directory.Exists(Records) ? Directory.EnumerateFiles(Records, "*.txt").Select(File.ReadAllText) : [];
        if (Official && Steam.SavedGame() is { } saved) paths = paths.Append(saved);
        foreach (var path in paths)
        {
            if (!Path.IsPathFullyQualified(path) || !Directory.Exists(Path.GetPathRoot(path)))
                throw new IOException($"已记录的 RaceRoom 目录所在磁盘无法访问：{path}");
            if (Steam.Normalize(path) is { } game) games.Add(game);
            else if (Directory.Exists(path))
                throw new IOException($"无法确认已记录的 RaceRoom 安装目录：{path}");
        }
        return games.Order(StringComparer.OrdinalIgnoreCase);
    }

    internal static void StartUninstall()
    {
        if (!Current.Equals(Uninstaller, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请从 Windows 的已安装应用打开卸载入口。");
        RequireToolClosed();
        var temp = Path.Combine(Path.GetTempPath(), $"r3e-wpf-uninstall-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        var exe = Path.Combine(temp, "uninstall.exe");
        File.Copy(Current, exe);
        Launch(exe, "--finish-uninstall", Environment.ProcessId.ToString());
    }

    internal static void FinishUninstall(int? priorPid)
    {
        if (priorPid is { } pid) WaitForExit(pid);
        using var operation = Lock();
        RequireToolClosed();
        LocalizationWorkflow.RestoreForUninstall(LocalizationOperations.SystemOperations, GamesForUninstall);
        Steam.RequireClosed();
        RequireToolClosed();
        var folder = FileOps.Direct(Folder);
        File.Delete(FileOps.Direct(Path.Combine(folder, ExeName)));
        File.Delete(FileOps.Direct(Path.Combine(folder, UninstallerName)));
        File.Delete(FileOps.Direct(Preference));
        File.Delete(FileOps.Direct(LaunchPreference));
        var records = FileOps.Direct(Records);
        if (Directory.Exists(records))
        {
            foreach (var record in Directory.EnumerateFiles(records, "*.txt"))
            {
                var name = Path.GetFileNameWithoutExtension(record);
                if (name.Length == 64 && name.All(char.IsAsciiHexDigit)) File.Delete(FileOps.Direct(record));
            }
            DeleteIfEmpty(records);
        }
        File.Delete(StartLink);
        File.Delete(DesktopLink);
        Registry.CurrentUser.DeleteSubKey(UninstallKey, throwOnMissingSubKey: false);
        DeleteIfEmpty(folder);
        if (priorPid is not null) ScheduleTempCleanup(Path.GetDirectoryName(Current)!);
    }

    private static void DeleteIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    internal static void WaitForExit(int pid)
    {
        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return; }
        using (process)
            if (!process.WaitForExit(30_000)) throw new IOException("等待旧程序退出超时。");
    }

    internal static void ScheduleTempCleanup(string directory)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if (!string.Equals(Path.GetDirectoryName(normalized), root, StringComparison.OrdinalIgnoreCase) ||
            !(Path.GetFileName(normalized).StartsWith("r3e-wpf-", StringComparison.Ordinal) ||
              Path.GetFileName(normalized).StartsWith("r3e-update-", StringComparison.Ordinal))) return;
        var escaped = normalized.Replace("'", "''", StringComparison.Ordinal);
        var script = $"Wait-Process -Id {Environment.ProcessId} -Timeout 60 -ErrorAction SilentlyContinue; " +
            $"Remove-Item -LiteralPath '{escaped}' -Recurse -Force -ErrorAction SilentlyContinue";
        var program = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        using var process = Process.Start(new ProcessStartInfo(program,
            "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
            { UseShellExecute = false, CreateNoWindow = true });
    }
}
