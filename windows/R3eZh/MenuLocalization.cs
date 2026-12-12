using System.Diagnostics;
using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace R3eZh;

internal sealed class MenuLocalization : IMenuSession
{
    private const string Origin = "https://game.raceroomracing.com";
    private const string Bridge = "location.origin === '" + Origin + "' && typeof window.gameClient === 'function'";
    private const string EventName = @"Local\RaceRoomHomeZhStop";
    private const string StoreSlug = @"[A-Za-z0-9._~%+&\-]+";
    private const string StoreRoute = $"/store(?:/(?:recommended|discounted|promotions|starter-pass|complete|cars(?:/{StoreSlug}(?:/{StoreSlug})?/[0-9]+)?|tracks(?:/{StoreSlug}/{StoreSlug}/[0-9]+)?|packs(?:/{StoreSlug}/[0-9]+)?))?";
    private const string CompetitionRoute = @"/competitions|/competition/[0-9]+";
    private static readonly Regex Route = new(
        @"\A(?:/game/menu/main|/game/menu/game_modes|/leaderboard|/my-lap-times|/leaderboard-rankings|/multiplayer-rankings|/news|/user-settings|" +
        CompetitionRoute + "|" + StoreRoute +
        @"|/users/[^/]+(?:/(?:races|statistics|achievements|leaderboards|follows))?" +
        @"|/game/menu/launcher/(?:single-race|championship|track-day|leaderboard-challenge|test-cars|competition)(?:/[A-Za-z0-9_-]+){0,2}" +
        @"|/ranked(?:/[^/]+){0,3}|/game/menu/launcher/multiplayer" +
        @"|/game-menu/(?:garage(?:/pitstopPreset)?|car-setup|replays|replay-hud|race-monitor|options(?:/[A-Za-z0-9_-]+){0,2}))\z");
    private static readonly Regex Endpoint = new(@"\A/devtools/page/[A-Za-z0-9_-]+\z");
    private static readonly Regex ProcessName = new(@"\A[\w .()\-]{1,64}\z");
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(3) };
    private static readonly HttpMessageInvoker SocketClient =
        new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });

    private readonly CancellationTokenSource cancellation = new();
    private Task? watcher;
    public string[] Paths { get; private set; } = [];

    internal static void CheckPort()
    {
        LocallyListening();
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[] table, ref int size, bool sort,
        int family, int tableClass, uint reserved);

    // TCP_TABLE_OWNER_PID_LISTENER. The IPv6 table also includes two scope IDs.
    private static IEnumerable<(IPAddress Address, int Pid)> Listeners(bool ipv6)
    {
        var buffer = new byte[4096];
        for (var attempt = 0; ; attempt++)
        {
            var size = buffer.Length;
            var status = GetExtendedTcpTable(buffer, ref size, false, ipv6 ? 23 : 2, 3, 0);
            if (status == 0) break;
            if (status != 122 || attempt >= 3 || size is < 4 or > 16777216)
                throw new IOException($"无法检查网页菜单端口（Windows {status}）。");
            buffer = new byte[size];
        }
        var stride = ipv6 ? 56 : 24;
        var count = BitConverter.ToUInt32(buffer);
        if (count > (buffer.Length - 4) / stride) throw new IOException("无法读取网页菜单端口。");
        for (var i = 0; i < count; i++)
        {
            var row = 4 + i * stride;
            if (BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(row + (ipv6 ? 20 : 8))) != 8080) continue;
            var address = new IPAddress(buffer.AsSpan(row + (ipv6 ? 0 : 4), ipv6 ? 16 : 4));
            yield return (address, BitConverter.ToInt32(buffer, row + stride - 4));
        }
    }

    private static bool LocallyListening()
    {
        var isIpv4 = false;
        var owners = new HashSet<string>();
        foreach (var (address, pid) in Listeners(false).Concat(Listeners(true)))
        {
            var owner = "未知进程";
            if (pid > 0)
            {
                try
                {
                    using var candidate = Process.GetProcessById(pid);
                    owner = candidate.ProcessName;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            if (!owner.Equals("RRRE64", StringComparison.OrdinalIgnoreCase))
            {
                owners.Add(owner == "未知进程" || !ProcessName.IsMatch(owner) ? "未知进程" : $"{owner}.exe");
                continue;
            }
            if (!address.Equals(IPAddress.Loopback) && !address.Equals(IPAddress.IPv6Loopback))
                throw new InvalidOperationException("RaceRoom 网页菜单端口超出本机回环地址。");
            isIpv4 |= address.Equals(IPAddress.Loopback);
        }
        if (owners.Count > 0)
            throw new InvalidOperationException($"网页菜单端口 8080 被占用（{string.Join("、", owners.Order().Take(5))}）。");
        return isIpv4;
    }

    private static async Task<(string Path, Uri Endpoint)[]?> Discover(CancellationToken token)
    {
        if (!LocallyListening()) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var response = await Client.GetAsync("http://127.0.0.1:8080/json/list",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var payload = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if (payload.Length + count > 1024 * 1024) throw new InvalidDataException("网页菜单页面列表过大。");
            payload.Write(buffer, 0, count);
        }
        var candidates = JsonNode.Parse(payload.ToArray())?.AsArray() ?? [];
        List<(string, Uri)> result = [];
        foreach (var page in candidates)
        {
            if (page?["type"]?.GetValue<string>() != "page" ||
                !Uri.TryCreate(page["url"]?.GetValue<string>(), UriKind.Absolute, out var pageUrl) ||
                pageUrl.GetLeftPart(UriPartial.Authority) != Origin || !string.IsNullOrEmpty(pageUrl.UserInfo) ||
                !Uri.TryCreate(page["webSocketDebuggerUrl"]?.GetValue<string>(), UriKind.Absolute, out var socket) ||
                socket.Scheme != "ws" || socket.Host is not ("127.0.0.1" or "localhost") || socket.Port != 8080 ||
                socket.Query.Length != 0 || socket.Fragment.Length != 0 || socket.UserInfo.Length != 0 ||
                !Endpoint.IsMatch(socket.AbsolutePath))
                continue;
            result.Add((pageUrl.AbsolutePath.TrimEnd('/'), new Uri($"ws://127.0.0.1:8080{socket.AbsolutePath}")));
        }
        return result.ToArray();
    }

    internal static (string Overlay, string Charts) Scripts()
    {
        static JsonObject Read(string name) => JsonNode.Parse(Assets.Read($"{name}-zh.json"))!.AsObject();
        var legacy = Read("legacy");
        var chartSettings = legacy["gameOptions"]!.AsObject();
        var charts = chartSettings["canvasText"]!.DeepClone();
        chartSettings.Remove("canvasText");
        var program = System.Text.Encoding.UTF8.GetString(Assets.Read("home-zh.js"));
        const string marker = "/* TRANSLATIONS */";
        if (program.IndexOf(marker, StringComparison.Ordinal) < 0 ||
            program.IndexOf(marker, StringComparison.Ordinal) != program.LastIndexOf(marker, StringComparison.Ordinal))
            throw new InvalidDataException("菜单译文脚本无效。");
        var home = Read("home");
        var config = Read("section");
        config["store"]!["route"] = StoreRoute;
        config["competitions"]!["route"] = CompetitionRoute;
        config["nav"] = home["nav"]!.DeepClone();
        config["home"] = new JsonObject { ["selectors"] = ".坯", ["text"] = home["text"]!.DeepClone() };
        var profile = config["leaderboards"]!["text"]!.DeepClone().AsObject();
        foreach (var (key, value) in config["profile"]!["text"]!.AsObject())
            profile[key] = value?.DeepClone();
        config["profile"]!["text"] = profile;
        config["profile"]!["achievements"] = Read("achievements");
        config["toolbar"] = Read("toolbar");
        foreach (var (key, value) in legacy) config[key] = value?.DeepClone();
        config["carSetup"] = Read("car-setup");
        config["drive"] = Read("drive");
        config["ranked"] = Read("ranked");
        return (program.Replace(marker, config.ToJsonString(), StringComparison.Ordinal) + "(false)",
            program.Replace(marker, charts.ToJsonString(), StringComparison.Ordinal) + "(true)");
    }

    public void Start(Action<string> log, Action<string> status)
    {
        if (watcher is not null) throw new InvalidOperationException("网页菜单汉化正在运行。");
        var signal = new EventWaitHandle(false, EventResetMode.ManualReset, EventName, out var created);
        if (!created)
        {
            signal.Dispose();
            throw new InvalidOperationException("另一个汉化工具的网页菜单监视正在运行。");
        }
        try
        {
            var scripts = Scripts();
            watcher = Task.Run(async () =>
            {
                using (signal)
                {
                    try
                    {
                        await Watch(scripts, signal, log, status, cancellation.Token);
                        status("已停用");
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                    catch (Exception ex) { status("准备失败"); log($"网页菜单：{ex.Message}"); }
                    finally { Paths = []; }
                }
            });
        }
        catch
        {
            signal.Dispose();
            throw;
        }
    }

    private async Task Watch((string Overlay, string Charts) scripts, EventWaitHandle signal, Action<string> log,
        Action<string> status, CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        var documents = new Dictionary<Uri, string>();
        var failures = new Dictionary<Uri, string>();
        var applied = false;
        var ready = false;
        using var pages = new PageConnections();
        while (!token.IsCancellationRequested && !signal.WaitOne(0))
        {
            (string Path, Uri Endpoint)[]? targets;
            try { targets = await Discover(token); }
            catch (HttpRequestException) { targets = []; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { targets = []; }
            if (targets is null && applied && !Steam.IsRunning()) return;
            var active = targets ?? [];
            Paths = active.Select(item => SafeRoute(item.Path)).Distinct().ToArray();
            var supported = active.Where(item => Route.IsMatch(item.Path)).ToArray();
            var current = supported.Select(item => item.Endpoint).ToHashSet();
            pages.Prune(current);
            foreach (var key in documents.Keys.Where(uri => !current.Contains(uri)).ToArray()) documents.Remove(key);
            foreach (var key in failures.Keys.Where(uri => !current.Contains(uri)).ToArray()) failures.Remove(key);

            foreach (var (path, endpoint) in supported)
            {
                if (signal.WaitOne(0)) return;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(4));
                    var page = await pages.Open(endpoint, timeout.Token);
                    var frame = await page.Call("Page.getFrameTree", new { });
                    var root = frame["frameTree"]!["frame"]!;
                    var frameId = root["id"]!.GetValue<string>();
                    var loader = root["loaderId"]?.GetValue<string>();
                    var document = $"{frameId}:{loader}";
                    if (loader is not null && documents.GetValueOrDefault(endpoint) == document) continue;
                    documents.Remove(endpoint);
                    if ((await page.Evaluate(Bridge))?.GetValue<bool>() != true) continue;
                    await page.Evaluate(scripts.Charts);
                    var result = await page.Evaluate(scripts.Overlay, await page.World(frameId));
                    if (AttachedLabels(result) is not int count) continue;
                    documents[endpoint] = document;
                    failures.Remove(endpoint);
                    applied = true;
                    log(count > 0 ? $"网页菜单已汉化：{SafeRoute(path)}（{count} 项）" :
                        $"网页菜单已连接：{SafeRoute(path)}，正在监视页面变化。");
                }
                catch (Exception ex) when (!token.IsCancellationRequested &&
                    ex is IOException or WebSocketException or OperationCanceledException or JsonException
                        or InvalidOperationException or HttpRequestException)
                {
                    pages.Close(endpoint);
                    documents.Remove(endpoint);
                    if (failures.GetValueOrDefault(endpoint) == ex.Message) continue;
                    failures[endpoint] = ex.Message;
                    log($"网页菜单暂时无法应用：{SafeRoute(path)}，{ex.Message}");
                }
            }
            if (!applied && DateTime.UtcNow >= deadline)
                throw new InvalidOperationException("等待 RaceRoom 网页菜单超时。");
            if (ready != (documents.Count > 0))
            {
                ready = documents.Count > 0;
                status(ready ? "已应用" : "等待游戏页面");
            }
            // The in-page observer handles SPA changes. Poll faster only while attaching.
            await Task.Delay(ready && documents.Count == current.Count ? 2000 : 700, token);
        }
    }

    // The observer may already be translating aria-labels before any visible text exists.
    internal static int? AttachedLabels(JsonNode? result) =>
        result?["active"]?.GetValue<bool>() == true && result["labels"] is JsonArray labels ? labels.Count : null;

    internal static string SafeRoute(string path) =>
        path.StartsWith("/users/", StringComparison.Ordinal) ? "/users/<用户>" :
        Route.IsMatch(path) ? path : "<未适配页面>";

    internal static async Task StopExisting()
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (EventWaitHandle.TryOpenExisting(EventName, out var existing))
        {
            using (existing) existing.Set();
            if (DateTime.UtcNow >= deadline) throw new InvalidOperationException("菜单汉化监视尚未退出。");
            await Task.Delay(150).ConfigureAwait(false);
        }
    }

    public async Task Stop()
    {
        await cancellation.CancelAsync();
        if (watcher is not null) await watcher;
    }

    internal static async Task Restore()
    {
        await StopExisting();
        if (!Steam.IsRunning()) return;
        var targets = await Discover(CancellationToken.None) ?? [];
        foreach (var (_, endpoint) in targets)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var page = await DebugPage.Connect(endpoint, timeout.Token);
            if ((await page.Evaluate(Bridge))?.GetValue<bool>() != true) continue;
            await page.Evaluate("globalThis.__r3eFfbChartZh?.stop()");
            var frame = await page.Call("Page.getFrameTree", new { });
            var id = frame["frameTree"]!["frame"]!["id"]!.GetValue<string>();
            await page.Evaluate("globalThis.__r3eHomeZh?.stop()", await page.World(id));
        }
    }

    public void Dispose() => cancellation.Dispose();

    // Owned exclusively by the single watcher. Reuse a socket only while the endpoint
    // is still present in the freshly validated, loopback-only target list.
    private sealed class PageConnections : IDisposable
    {
        private readonly Dictionary<Uri, DebugPage> open = [];
        internal async Task<DebugPage> Open(Uri endpoint, CancellationToken token)
        {
            if (!open.TryGetValue(endpoint, out var page))
                open[endpoint] = page = await DebugPage.Connect(endpoint, token);
            page.Token = token;
            return page;
        }

        internal void Close(Uri endpoint)
        {
            if (open.Remove(endpoint, out var page)) page.Dispose();
        }

        internal void Prune(HashSet<Uri> current)
        {
            foreach (var endpoint in open.Keys.Where(uri => !current.Contains(uri)).ToArray()) Close(endpoint);
        }

        public void Dispose()
        {
            foreach (var page in open.Values) page.Dispose();
        }
    }

    private sealed class DebugPage(ClientWebSocket socket, CancellationToken initialToken) : IDisposable
    {
        internal CancellationToken Token { private get; set; } = initialToken;
        private int sequence;

        internal static async Task<DebugPage> Connect(Uri uri, CancellationToken token)
        {
            var socket = new ClientWebSocket();
            try
            {
                await socket.ConnectAsync(uri, SocketClient, token);
                return new DebugPage(socket, token);
            }
            catch { socket.Dispose(); throw; }
        }

        internal async Task<JsonNode> Call(string method, object parameters)
        {
            var token = Token;
            var id = ++sequence;
            var request = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
            await socket.SendAsync(request, WebSocketMessageType.Text, true, token);
            var buffer = new byte[16384];
            while (true)
            {
                using var output = new MemoryStream();
                WebSocketReceiveResult response;
                do
                {
                    response = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (response.MessageType != WebSocketMessageType.Text || output.Length + response.Count > 4 * 1024 * 1024)
                        throw new IOException("网页菜单返回了无效消息。");
                    output.Write(buffer, 0, response.Count);
                } while (!response.EndOfMessage);
                var node = JsonNode.Parse(output.ToArray());
                if (node?["id"]?.GetValue<int>() != id) continue;
                return node["result"] ?? throw new IOException($"游戏网页菜单未能完成 {method}。");
            }
        }

        internal async Task<JsonNode?> Evaluate(string expression, int? context = null)
        {
            var parameters = new Dictionary<string, object> { ["expression"] = expression,
                ["returnByValue"] = true, ["silent"] = true };
            if (context is not null) parameters["contextId"] = context.Value;
            var result = await Call("Runtime.evaluate", parameters);
            if (result["exceptionDetails"] is not null) throw new IOException("游戏网页未能运行译文脚本。");
            return result["result"]?["value"];
        }

        internal async Task<int> World(string frameId) =>
            (await Call("Page.createIsolatedWorld", new { frameId, worldName = "r3e-home-zh" }))
                ["executionContextId"]!.GetValue<int>();

        public void Dispose() => socket.Dispose();
    }
}
