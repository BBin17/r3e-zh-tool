namespace R3eZh;

internal static class WorkflowChecks
{
    private sealed class TrackingContext : SynchronizationContext
    {
        public bool Posted { get; private set; }
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Posted = true;
            base.Post(callback, state);
        }
    }

    private sealed class Session(List<string> trace) : IMenuSession
    {
        public string[] Paths => ["/menu"];
        public void Start(Action<string> log, Action<string> status) => trace.Add("start");
        public Task Stop() { trace.Add("stop"); return Task.CompletedTask; }
        public void Dispose() => trace.Add("dispose");
    }

    internal static async Task Run()
    {
        var trace = new List<string>();
        var operations = new LocalizationOperations(
            (_, option) =>
            {
                trace.Add(option.Title);
                return include => trace.Add($"launch:{include}");
            },
            () => trace.Add("port"),
            game => trace.Add($"remember:{game}"),
            (_, source, _) => { trace.Add($"install:{source}"); return "base"; },
            _ => { trace.Add("hud"); return "hud"; },
            () => new Session(trace),
            () => trace.Add("closed"),
            async () => { await Task.Yield(); trace.Add("menu"); },
            game => { trace.Add($"hud:{game}"); return "hud"; },
            game => { trace.Add($"base:{game}"); return "base"; });

        static LocalizationWorkflow Create(LocalizationOperations ops) => new(ops, _ => { }, _ => { });
        Task<bool> Launch(LocalizationWorkflow workflow, bool proceed = false) =>
            workflow.Launch("game", "csv", new(Steam.LaunchMode.SteamDefault, "steam"),
                (issue, _) => { trace.Add(issue.ToString()); return proceed; },
                () => { trace.Add("base-ready"); return Task.CompletedTask; },
                () => trace.Add("hud-ready"), _ => { });

        void Expect(params string[] expected)
        {
            if (!trace.SequenceEqual(expected))
                throw new Exception($"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", trace)}]");
            trace.Clear();
        }

        var portBusy = operations with { CheckPort = () => throw new InvalidOperationException("port busy") };
        if (await Launch(Create(portBusy))) throw new Exception("cancelled port check launched game");
        Expect("steam", "MenuPort");

        var baseFailure = operations with { InstallBase = (_, _, _) => throw new IOException("base failure") };
        if (await Launch(Create(baseFailure))) throw new Exception("cancelled base install launched game");
        Expect("steam", "port", "remember:game", "BaseText");
        if (!await Launch(Create(baseFailure with { CheckPort = portBusy.CheckPort }), true))
            throw new Exception("confirmed degraded launch cancelled");
        Expect("steam", "MenuPort", "remember:game", "BaseText", "hud", "hud-ready", "launch:False");

        var hudFailure = operations with { InstallHud = _ => throw new IOException("hud failure") };
        try { await Launch(Create(hudFailure)); throw new Exception("HUD failure ignored"); }
        catch (IOException ex) when (ex.Message == "hud failure") { }
        Expect("steam", "port", "remember:game", "install:csv", "base-ready");

        var launchFailure = Create(operations with { PrepareLaunch = (_, _) => _ => throw new IOException("launch failure") });
        try { await Launch(launchFailure); throw new Exception("launch failure ignored"); }
        catch (IOException ex) when (ex.Message == "launch failure") { }
        if (launchFailure.HasMenu) throw new Exception("watcher leaked on launch failure");
        Expect("port", "remember:game", "install:csv", "base-ready", "hud", "hud-ready", "start", "stop", "dispose");

        var running = false;
        var workflow = Create(operations with
        {
            RequireClosed = () => { if (running) throw new InvalidOperationException("running"); }
        });
        if (!await Launch(workflow) || workflow.MenuPaths.Single() != "/menu")
            throw new Exception("missing active menu");
        Expect("steam", "port", "remember:game", "install:csv", "base-ready", "hud", "hud-ready", "start", "launch:True");
        running = true;
        try { await workflow.Restore(() => ["A"]); throw new Exception("running guard bypassed"); }
        catch (InvalidOperationException ex) when (ex.Message == "running") { }
        Expect();
        running = false;
        await workflow.Restore(() => ["A"]);
        await workflow.StopMenu();
        Expect("stop", "dispose", "menu", "hud:A", "base:A");

        var failures = operations with
        {
            RestoreMenu = () => throw new IOException("menu failed"),
            RestoreHud = game => game == "A" ? throw new IOException("HUD failed") : operations.RestoreHud(game),
            RestoreBase = game => game == "A" ? throw new IOException("base failed") : operations.RestoreBase(game)
        };
        try
        {
            LocalizationWorkflow.RestoreForUninstall(failures, () => ["A", "B"]);
            throw new Exception("incomplete restore allowed uninstall");
        }
        catch (IOException ex) when (ex.Message.Contains("menu failed") && ex.Message.Contains("A · 赛中 HUD：HUD failed")
            && ex.Message.Contains("A · 基础文本：base failed")) { }
        Expect("closed", "closed", "closed", "closed", "hud:B", "closed", "base:B");
        var context = new TrackingContext();
        var original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try { LocalizationWorkflow.RestoreForUninstall(operations, () => ["A"]); }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
        if (context.Posted) throw new Exception("uninstall depends on caller's synchronization context");
        Expect("closed", "menu", "closed", "hud:A", "closed", "base:A");

        var checks = 0;
        var restarted = operations with
        {
            RequireClosed = () => { if (++checks == 3) throw new InvalidOperationException("restarted"); }
        };
        try { await Create(restarted).Restore(() => ["A", "B"]); throw new Exception("game restart ignored"); }
        catch (IOException ex) when (ex.Message.Contains("restarted")) { }
        Expect("menu", "hud:A");
        Console.WriteLine("PASS launch cancellation, degraded launch, session cleanup, restore guards and uninstall");
    }
}
