using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace R3eZh;

internal static class Steam
{
    internal static readonly string LocalizationPath = Path.Combine("Game", "GameData", "General", "Localization.jca");
    private const string AppId = "211500";
    private const string AppManifest = "appmanifest_" + AppId + ".acf";
    private static readonly Regex VdfToken = new("""\G(?:\s+|//[^\r\n]*|[{}]|"(?:\\[^\r\n]|[^"\\\r\n])*")""");
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly string[] GameProcessNames = ["RRRE64", "RRRE", "RRRELauncher"];

    internal static bool IsRunning()
    {
        foreach (var name in GameProcessNames)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) return true;
        }
        return false;
    }

    internal static void RequireClosed()
    {
        if (IsRunning()) throw new InvalidOperationException("请先完全退出 RaceRoom 和启动器。");
    }

    internal static string? Normalize(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return null;
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetFileName(folder).Equals("Game", StringComparison.OrdinalIgnoreCase))
            folder = Path.GetDirectoryName(folder)!;
        return Directory.Exists(Path.Combine(folder, "Game", "GameData")) ? folder : null;
    }

    internal static string? SavedGame()
    {
        var segments = new[] { "My Games", "SimBin", "RaceRoom Racing Experience", "GameInstallDir.ini" };
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents") };
        foreach (var root in roots.Where(root => Path.IsPathFullyQualified(root)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var ini = Path.Combine([root, .. segments]);
            if (!File.Exists(ini)) continue;
            var entry = File.ReadLines(ini).FirstOrDefault(line =>
                line.StartsWith("GameInstallDir=", StringComparison.OrdinalIgnoreCase));
            if (entry is not null) return entry[(entry.IndexOf('=') + 1)..].Trim().Trim('"');
        }
        return null;
    }

    internal static IEnumerable<string> Libraries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is not string location || !Path.IsPathFullyQualified(location))
            yield break;
        var root = Path.GetFullPath(location);
        yield return root;
        var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match match in Regex.Matches(File.ReadAllText(vdf), """"path"\s+"([^"]+)""""))
        {
            var library = match.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal);
            if (Path.IsPathFullyQualified(library)) yield return Path.GetFullPath(library);
        }
    }

    internal static IEnumerable<string> FindGames()
    {
        var paths = new[] { SavedGame() }.Concat(Libraries().Select(library =>
            Path.Combine(library, "steamapps", "common", "raceroom racing experience")));
        return paths.Select(Normalize).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? AppPath(string game)
    {
        var common = Directory.GetParent(game);
        if (common?.Name.Equals("common", StringComparison.OrdinalIgnoreCase) != true ||
            common.Parent?.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        return Path.Combine(common.Parent.FullName, AppManifest);
    }

    internal static string? Build(string game)
    {
        var app = AppPath(game);
        if (app is null || !File.Exists(app)) return null;
        return Value(State(ReadBounded(app, 1 << 20)), "buildid");
    }

    // Use the same folder order as the launcher, then check pre-x64 layouts.
    internal static IEnumerable<string> GameBinaries(string game, bool includeCosmo = false)
    {
        var root = Path.Combine(game, "Game");
        foreach (var folder in LaunchOptions.Select(option => option.Folder).OfType<string>().Distinct().Append(""))
        {
            var directory = Path.Combine(root, folder);
            yield return FileOps.Direct(Path.Combine(directory, "RRRE64.exe"));
            if (folder.Length == 0) yield return FileOps.Direct(Path.Combine(directory, "RRRE.exe"));
            if (includeCosmo) yield return FileOps.Direct(Path.Combine(directory, "cosmo.dll"));
        }
    }

    internal static string? ExeVersion(string game)
    {
        var file = GameBinaries(game).FirstOrDefault(File.Exists);
        if (file is null) return null;
        var info = FileVersionInfo.GetVersionInfo(file);
        return info.FileVersion is null ? null :
            $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
    }

    internal static string ForGame(string game)
    {
        RequireClosed();
        var libraries = Libraries().ToArray();
        var exe = libraries.Select(root => Path.Combine(root, "steam.exe")).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("未找到 Steam，请确认 Steam 已安装。");
        var matches = libraries.Select(root => Path.Combine(root, "steamapps"))
            .Where(root => File.Exists(Path.Combine(root, AppManifest)))
            .Select(root => Normalize(Path.Combine(root, "common", "raceroom racing experience")))
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!matches.SetEquals([game]))
            throw new InvalidOperationException("请选择当前 Steam 注册的 RaceRoom 安装目录。");
        return exe;
    }

    internal enum LaunchMode { SteamDefault, Ask, Standard, OpenXr, Dxvk, OpenXrDxvk }

    internal sealed record LaunchOption(LaunchMode Mode, string Title, string? Folder = null, bool Vr = false);

    internal static readonly IReadOnlyList<LaunchOption> LaunchOptions =
    [
        new(LaunchMode.SteamDefault, "跟随 Steam 设置"),
        new(LaunchMode.Ask, "每次启动时询问"),
        new(LaunchMode.Standard, "普通模式", "x64"),
        new(LaunchMode.OpenXr, "OpenXR（VR）", "x64", Vr: true),
        new(LaunchMode.Dxvk, "DXVK", "x64dxvk"),
        new(LaunchMode.OpenXrDxvk, "OpenXR（VR）+ DXVK", "x64dxvk", Vr: true)
    ];

    internal static ProcessStartInfo CreateLaunch(string steam, string game, LaunchOption option)
    {
        if (option.Mode == LaunchMode.SteamDefault)
        {
            var start = new ProcessStartInfo(steam) { UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(steam)! };
            start.ArgumentList.Add("-applaunch");
            start.ArgumentList.Add(AppId);
            return start;
        }

        var folder = Path.Combine(game, "Game", option.Folder ??
            throw new InvalidOperationException("请先选择具体的 RaceRoom 启动模式。"));
        var exe = FileOps.Direct(Path.Combine(folder, "RRRE64.exe"));
        if (!File.Exists(exe))
            throw new FileNotFoundException($"找不到「{option.Title}」的游戏程序。请在 Steam 验证游戏文件完整性。", exe);

        var direct = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
        direct.Environment["SteamAppId"] = AppId;
        direct.Environment["SteamGameId"] = AppId;
        if (option.Vr) direct.ArgumentList.Add("-vr");
        return direct;
    }

    internal static void RequireClientFor(LaunchOption option)
    {
        if (option.Mode == LaunchMode.SteamDefault) return;
        using var current = Process.GetCurrentProcess();
        var clients = Process.GetProcessesByName("steam");
        try
        {
            if (!clients.Any(client => client.SessionId == current.SessionId))
                throw new InvalidOperationException("请先在当前 Windows 会话打开并登录 Steam，再使用指定的启动模式。");
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    internal static void Launch(ProcessStartInfo start, bool webDev)
    {
        RequireClosed();
        if (webDev) start.ArgumentList.Add("-webdev");
        using var process = Process.Start(start) ?? throw new IOException("未能启动 RaceRoom。");
    }

    internal sealed record Fingerprint(string AppHash, ulong Size, string Sha1)
    {
        internal bool Matches(byte[] data) => (ulong)data.LongLength == Size &&
            Convert.ToHexString(SHA1.HashData(data)) == Sha1;
    }

    internal static Fingerprint? OfficialFile(string game, string build) =>
        OfficialFile(game, build, Libraries());

    internal static Fingerprint? OfficialFile(string game, string build, IEnumerable<string> libraries)
    {
        try
        {
            var app = AppPath(game);
            if (app is null) return null;
            var data = ReadBounded(app, 1 << 20);
            var state = State(data);
            if (Value(state, "appid") != "211500" || Value(state, "buildid") != build ||
                Value(state, "stateflags") != "4" ||
                !string.Equals(Value(state, "installdir"), Path.GetFileName(game), StringComparison.OrdinalIgnoreCase) ||
                state.GetValueOrDefault("installeddepots") is not Dictionary<string, object> depots ||
                depots.Count is 0 or > 32)
                return null;
            var steamApps = Path.GetDirectoryName(app)!;
            var caches = new[] { steamApps, Path.GetDirectoryName(steamApps)! }
                .Concat(libraries.SelectMany(library => new[] { library, Path.Combine(library, "steamapps") }))
                .Select(path => Path.Combine(path, "depotcache")).Distinct(StringComparer.OrdinalIgnoreCase);
            Fingerprint? found = null;
            foreach (var (depot, entry) in depots)
            {
                var manifest = entry is Dictionary<string, object> row ? Value(row, "manifest") : null;
                if (!TryId(depot, out var depotId) || !TryId(manifest, out var manifestId))
                    return null;
                var cache = caches.Select(path => Path.Combine(path, $"{depot}_{manifest}.manifest"))
                    .FirstOrDefault(File.Exists);
                if (cache is null) return null;
                var result = FindDepotFile(ReadBounded(cache, 64 << 20), depotId, manifestId);
                if (result is not { } file) continue;
                if (found is not null) return null;
                found = new Fingerprint(FileOps.Hash(data), file.Size, Convert.ToHexString(file.Hash));
            }
            return found;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static bool TryId(string? input, out ulong id)
    {
        id = 0;
        return input is { Length: > 0 and <= 20 } && input[0] != '0' &&
            input.All(char.IsAsciiDigit) && ulong.TryParse(input, out id);
    }

    private static byte[] ReadBounded(string path, int limit)
    {
        using var input = File.OpenRead(path);
        if (input.Length > limit) throw new InvalidDataException("Steam 清单超出大小限制。");
        var bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("Steam 清单在读取期间发生变化。");
        return bytes;
    }

    private static string? Value(Dictionary<string, object> node, string key) =>
        node.GetValueOrDefault(key) as string;

    private static Dictionary<string, object> State(byte[] data)
    {
        var text = Utf8.GetString(data).TrimStart('\uFEFF');
        var stack = new Stack<Dictionary<string, object>>();
        stack.Push(new(StringComparer.OrdinalIgnoreCase));
        string? key = null;
        for (var offset = 0; offset < text.Length;)
        {
            var match = VdfToken.Match(text, offset);
            if (!match.Success) throw new InvalidDataException("Steam 清单格式无效。");
            offset += match.Length;
            var token = match.Value;
            if (char.IsWhiteSpace(token[0]) || token.StartsWith("//", StringComparison.Ordinal)) continue;
            if (token == "{" && key is not null && stack.Count < 16)
            {
                var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                if (!stack.Peek().TryAdd(key, child)) throw new InvalidDataException("Steam 清单存在重复字段。");
                stack.Push(child);
                key = null;
            }
            else if (token == "}" && key is null && stack.Count > 1)
                stack.Pop();
            else if (token[0] == '"')
            {
                var value = Regex.Replace(token[1..^1], """\\(["\\])""", "$1");
                if (key is null) key = value;
                else
                {
                    if (!stack.Peek().TryAdd(key, value)) throw new InvalidDataException("Steam 清单存在重复字段。");
                    key = null;
                }
            }
            else throw new InvalidDataException("Steam 清单结构无效。");
        }
        return stack.Count == 1 && key is null &&
            stack.Peek().GetValueOrDefault("appstate") is Dictionary<string, object> state
            ? state : throw new InvalidDataException("Steam 清单不完整。");
    }

    private static (ulong Size, byte[] Hash)? FindDepotFile(byte[] data, ulong depot, ulong manifest)
    {
        var remaining = data.AsMemory();
        uint[] markers = [0x71F617D0, 0x1F4812BE, 0x1B81B817];
        var sections = new ReadOnlyMemory<byte>[3];
        for (var i = 0; i < markers.Length; i++)
        {
            if (remaining.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(remaining.Span) != markers[i])
                throw new InvalidDataException("Steam Depot 段格式无效。");
            var size = BinaryPrimitives.ReadUInt32LittleEndian(remaining.Span[4..]);
            if (size > remaining.Length - 8) throw new InvalidDataException("Steam Depot 段不完整。");
            sections[i] = remaining.Slice(8, (int)size);
            remaining = remaining[(8 + (int)size)..];
        }
        if (remaining.Length != 4 || BinaryPrimitives.ReadUInt32LittleEndian(remaining.Span) != 0x32C415AB)
            throw new InvalidDataException("Steam Depot 清单不完整。");
        var metadata = Select(sections[1], (1, 0), (2, 0), (4, 0));
        if (metadata.GetValueOrDefault(1).Value != depot || metadata.GetValueOrDefault(2).Value != manifest ||
            metadata.GetValueOrDefault(4).Value != 0)
            throw new InvalidDataException("Steam Depot 清单身份不匹配或文件名已加密。");
        (ulong, byte[])? found = null;
        foreach (var mapping in Fields(sections[0]))
        {
            if (mapping.Id != 1) continue;
            if (mapping.Wire != 2) throw new InvalidDataException("Steam Depot 文件映射无效。");
            var fields = Select(mapping.Data, (1, 2), (2, 0), (3, 0), (5, 2), (7, 2));
            var name = Utf8.GetString(fields.GetValueOrDefault(1).Data.Span).TrimEnd('\0').Replace('\\', '/');
            if (!name.Equals(LocalizationPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
            var size = fields.GetValueOrDefault(2).Value;
            var hash = fields.GetValueOrDefault(5).Data;
            if (found is not null || size == 0 || hash.Length != 20 ||
                (fields.GetValueOrDefault(3).Value & (64 | 512)) != 0 || fields.GetValueOrDefault(7).Data.Length != 0)
                throw new InvalidDataException("Steam Depot 文件校验信息不明确。");
            found = (size, hash.ToArray());
        }
        return found;
    }

    private readonly record struct Field(int Id, int Wire, ulong Value, ReadOnlyMemory<byte> Data);

    private static Dictionary<int, Field> Select(ReadOnlyMemory<byte> input, params (int Id, int Wire)[] schema)
    {
        var expected = schema.ToDictionary(item => item.Id, item => item.Wire);
        var result = new Dictionary<int, Field>();
        foreach (var field in Fields(input))
            if (expected.TryGetValue(field.Id, out var wire) && (wire != field.Wire || !result.TryAdd(field.Id, field)))
                throw new InvalidDataException("Steam Depot 清单字段无效或重复。");
        return result;
    }

    private static IEnumerable<Field> Fields(ReadOnlyMemory<byte> input)
    {
        var offset = 0;
        while (offset < input.Length)
        {
            var tag = Varint(input.Span, ref offset);
            if (tag >> 3 is 0 or >= 1 << 29) throw new InvalidDataException("Steam Depot 字段编号无效。");
            var id = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            if (wire == 0)
            {
                yield return new Field(id, wire, Varint(input.Span, ref offset), default);
                continue;
            }
            var length = wire switch
            {
                1 => 8UL, 2 => Varint(input.Span, ref offset), 5 => 4UL,
                _ => throw new InvalidDataException("Steam Depot 清单字段类型无效。")
            };
            if (length > (ulong)(input.Length - offset))
                throw new InvalidDataException("Steam Depot 清单字段不完整。");
            yield return new Field(id, wire, 0, input.Slice(offset, (int)length));
            offset += (int)length;
        }
    }

    private static ulong Varint(ReadOnlySpan<byte> input, ref int offset)
    {
        ulong result = 0;
        for (var shift = 0; shift < 64 && offset < input.Length; shift += 7)
        {
            var value = input[offset++];
            if (shift == 63 && value > 1) break;
            result |= (ulong)(value & 127) << shift;
            if (value < 128) return result;
        }
        throw new InvalidDataException("Steam Depot 清单整数无效。");
    }
}
