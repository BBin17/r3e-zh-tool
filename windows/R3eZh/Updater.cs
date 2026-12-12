using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace R3eZh;

internal static class Updater
{
    internal const string Project = "https://github.com/BBin17/r3e-zh-tool";
    private const string Api = "https://api.github.com/repos/BBin17/r3e-zh-tool/releases";
    private const int MaxAsset = 250 * 1024 * 1024;
    private static readonly Regex TagFormat = new(@"\Av[0-9]+(?:\.[0-9]+){1,3}\z");
    private static readonly Regex ShaFormat = new(@"\A[a-f0-9]{64}\z");
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static string? Mirror { get; } = ReadMirror();

    internal sealed record Release(string Tag, string Notes, Dictionary<string, Uri> Assets, bool Mirrored);
    internal sealed record Source(Release Release, string Hash);

    static Updater() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("R3E-ZH-Tool-updater");

    private static string? ReadMirror()
    {
        if (!Assets.Has("update-mirror.txt")) return null;
        var slug = Encoding.ASCII.GetString(Assets.Read("update-mirror.txt")).Trim();
        return Regex.IsMatch(slug, @"\A[A-Za-z0-9_-]+/[A-Za-z0-9_][A-Za-z0-9_.-]*\z")
            ? $"https://gitee.com/api/v5/repos/{slug}/releases" : null;
    }

    internal static async Task<Release?> Check()
    {
        if (!Assets.SignedBuild || !Installation.Official) return null;
        Release release;
        try { release = await ReadRelease(Api + "/latest", false); }
        catch (Exception ex) when (Mirror is not null && IsNetworkError(ex))
        {
            release = await ReadRelease(Mirror + "/latest", true);
            if (IsNewer(release.Tag)) await Checksum(release);
        }
        return IsNewer(release.Tag) ? release : null;
    }

    private static bool IsNewer(string tag) => NormalizeVersion(tag[1..]) >
        NormalizeVersion(Installation.Version.Split('-')[0]);

    private static Version NormalizeVersion(string value)
    {
        var v = Version.Parse(value);
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }

    private static bool IsNetworkError(Exception ex) =>
        ex is IOException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException
            or InvalidOperationException or FormatException or ArgumentException;

    private static async Task<Release> ReadRelease(string url, bool mirrored)
    {
        var json = JsonNode.Parse(await ReadSmall(new Uri(url), 1024 * 1024))?.AsObject()
            ?? throw new InvalidDataException("更新信息格式无效。");
        var tag = json["tag_name"]?.GetValue<string>() ?? "";
        if (!TagFormat.IsMatch(tag) || !Version.TryParse(tag[1..], out _) || json["assets"] is not JsonArray assets)
            throw new InvalidDataException("更新版本信息格式无效。");
        var downloads = new Dictionary<string, Uri>(StringComparer.Ordinal);
        foreach (var asset in assets)
            if (asset?["name"]?.GetValue<string>() is { } name &&
                Uri.TryCreate(asset["browser_download_url"]?.GetValue<string>(), UriKind.Absolute, out var uri) &&
                uri.Scheme == "https" && uri.UserInfo.Length == 0)
                downloads.TryAdd(name, uri);
        return new Release(tag, mirrored ? "" : json["body"]?.GetValue<string>() ?? "", downloads, mirrored);
    }

    private static async Task<byte[]> ReadSmall(Uri uri, int limit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("更新文件超过支持的大小。");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    internal static string VerifyManifest(string tag, byte[] sums, byte[] signature)
    {
        return ReleaseManifest.Verify(tag, sums, signature, Assets.Read(TranslationFormat.PublicKey));
    }

    private static async Task<string> Checksum(Release release)
    {
        if (!release.Assets.ContainsKey(Installation.ExeName) || !release.Assets.TryGetValue(ReleaseManifest.Checksums, out var sums) ||
            !release.Assets.TryGetValue(ReleaseManifest.Signature, out var signature))
            throw new InvalidDataException("发布版本缺少校验附件。");
        var manifestTask = ReadSmall(sums, 64 * 1024);
        var signatureTask = ReadSmall(signature, 64);
        await Task.WhenAll(manifestTask, signatureTask);
        return VerifyManifest(release.Tag, await manifestTask, await signatureTask);
    }

    // Each candidate must supply its own signed checksum for the requested tag.
    // An invalid optional mirror cannot veto an already verified primary.
    internal static async Task<(Source Primary, Source? Alternate)> ResolveSources(Release release,
        Func<Release, Task<string>> checksum, Func<Task<Release>>? readMirror)
    {
        Source? primary = null;
        Exception? cause = null;
        try { primary = new Source(release, await checksum(release)); }
        catch (Exception ex) when (ex is InvalidDataException || IsNetworkError(ex)) { cause = ex; }
        if (readMirror is not null)
        {
            try
            {
                var mirror = await readMirror();
                if (mirror.Tag == release.Tag)
                {
                    var hash = await checksum(mirror);
                    var verified = new Source(mirror, hash);
                    if (primary is null) return (verified, null);
                    if (hash == primary.Hash) return (primary, verified);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || IsNetworkError(ex)) { cause ??= ex; }
        }
        if (primary is null) throw new IOException($"没有通过签名校验的更新源：{cause?.Message}", cause);
        return (primary, null);
    }

    internal static async Task<(string Directory, string Hash)> Download(Release release, Action<double> progress)
    {
        var (primary, alternate) = await ResolveSources(release, Checksum, !release.Mirrored && Mirror is not null
            ? () => ReadRelease($"{Mirror}/tags/{release.Tag}", true) : null);
        Exception? cause = null;
        if (alternate is not null)
        {
            var speeds = await Task.WhenAll(Measure(primary), Measure(alternate));
            if (speeds[1] > speeds[0] * 1.10) (primary, alternate) = (alternate, primary);
        }
        foreach (var source in new[] { primary, alternate }.OfType<Source>())
        {
            var directory = Path.Combine(Path.GetTempPath(), $"r3e-wpf-update-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                await DownloadAsset(source, Path.Combine(directory, "payload.exe"), progress);
                return (directory, source.Hash);
            }
            catch (Exception ex) when (IsNetworkError(ex))
            {
                Directory.Delete(directory, true);
                cause ??= ex;
            }
        }
        throw new IOException($"无法下载已签名的更新：{cause?.Message}", cause);
    }

    private static async Task<double> Measure(Source source)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var request = new HttpRequestMessage(HttpMethod.Get, source.Release.Assets[Installation.ExeName]);
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1024 * 1024 - 1);
        var clock = Stopwatch.StartNew();
        var total = 0;
        try
        {
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
            response.EnsureSuccessStatusCode();
            using var input = await response.Content.ReadAsStreamAsync(cancellation.Token);
            var buffer = new byte[65536];
            while (total < 1024 * 1024)
            {
                var count = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, 1024 * 1024 - total)), cancellation.Token);
                if (count == 0) break;
                total += count;
            }
        }
        catch (Exception ex) when (IsNetworkError(ex)) { }
        return total / Math.Max(clock.Elapsed.TotalSeconds, .001);
    }

    private static async Task DownloadAsset(Source source, string path, Action<double> progress)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var response = await Client.GetAsync(source.Release.Assets[Installation.ExeName],
            HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var length = response.Content.Headers.ContentLength;
        if (length > MaxAsset) throw new IOException("更新程序超过支持的大小。");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var input = await response.Content.ReadAsStreamAsync(timeout.Token))
        {
            var buffer = new byte[65536];
            int count;
            progress(0);
            while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
            {
                if (file.Length + count > MaxAsset) throw new IOException("更新程序超过支持的大小。");
                await file.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                if (length is > 0) progress(file.Length * 100.0 / length.Value);
            }
            file.Flush(true);
        }
        if (FileOps.HashFile(path) != source.Hash) throw new IOException("更新程序 SHA256 校验失败。");
    }

    internal static void StartHelper(string directory, string hash)
    {
        var staged = Path.Combine(directory, "payload.exe");
        if (FileOps.HashFile(staged) != hash) throw new IOException("更新程序 SHA256 校验失败。");
        var helper = Path.Combine(directory, "helper.exe");
        File.Copy(Installation.Current, helper);
        Installation.Launch(helper, "--native-update", Environment.ProcessId.ToString(), Installation.Current, staged, hash);
    }

#if LEGACY_PYTHON_UPGRADE
    internal static void ApplyLegacyHelper(int priorPid, string target, string source, string hash)
    {
        var staged = Path.GetFullPath(source);
        var destination = Path.GetFullPath(target);
        var folder = Path.GetDirectoryName(destination)!;
        if (!string.Equals(Path.GetDirectoryName(staged), folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("旧版升级文件目录不匹配。");

        var name = Path.GetFileName(staged);
        var helperHash = FileOps.HashFile(Installation.Current)!;
        string? marker = null;
        if (name.Equals("R3E-ZH-Tool.new.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Older Python clients pass a CSV path in the final argument instead of a digest.
            marker = FileOps.Direct(Path.Combine(folder, "zh-translations.new.csv"));
            if (!string.Equals(marker, Path.GetFullPath(hash), StringComparison.OrdinalIgnoreCase) ||
                new FileInfo(marker).Length != ReleaseManifest.Marker.Length ||
                !File.ReadAllBytes(marker).AsSpan().SequenceEqual(ReleaseManifest.Marker))
                throw new InvalidDataException("旧版升级兼容文件校验失败。");
            hash = helperHash;
        }
        else if (!name.StartsWith(".r3e-update-", StringComparison.Ordinal) ||
            !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !ShaFormat.IsMatch(hash) || helperHash != hash)
            throw new InvalidDataException("旧版升级文件校验失败。");

        ApplyHelper(priorPid, destination, staged, hash);
        File.Delete(staged);
        if (marker is not null) File.Delete(marker);
    }
#endif

    internal static void ApplyHelper(int priorPid, string target, string source, string hash)
    {
        if (!Installation.Official || !ShaFormat.IsMatch(hash) ||
            !Path.GetFileName(target).Equals(Installation.ExeName, StringComparison.OrdinalIgnoreCase) ||
            FileOps.HashFile(source) != hash)
            throw new InvalidDataException("更新程序校验失败。");
        Installation.WaitForExit(priorPid);
        using (Installation.Lock())
        {
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
            if (actual != hash) throw new InvalidDataException("更新 SHA256 校验失败。");
            input.Position = 0;
            try
            {
                FileOps.Write(target, input, waitForUnlock: TimeSpan.FromSeconds(120));
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException($"无法写入更新文件：{target}。请确认安装目录可写，再运行安装包覆盖安装。", ex);
            }
            try
            {
                Installation.Register(target);
                if (string.Equals(target, Installation.Executable, StringComparison.OrdinalIgnoreCase))
                    Installation.RefreshShortcuts(target);
            }
            finally { Installation.Launch(target); }
        }
        Installation.ScheduleTempCleanup(Path.GetDirectoryName(Installation.Current)!);
    }
}
