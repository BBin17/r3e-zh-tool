namespace R3eZh;

internal enum LaunchIssue { MenuPort, BaseText }

internal interface IMenuSession : IDisposable
{
    string[] Paths { get; }
    void Start(Action<string> log, Action<string> status);
    Task Stop();
}

// Preparing a launch validates the Steam installation before touching the game.
// The returned action rechecks the client immediately before starting the process.
internal sealed record LocalizationOperations(
    Func<string, Steam.LaunchOption, Action<bool>> PrepareLaunch,
    Action CheckPort,
    Action<string> RememberGame,
    Func<string, string?, Action<string>, string> InstallBase,
    Func<string, string> InstallHud,
    Func<IMenuSession> CreateMenu,
    Action RequireClosed,
    Func<Task> RestoreMenu,
    Func<string, string> RestoreHud,
    Func<string, string> RestoreBase)
{
    internal static LocalizationOperations SystemOperations { get; } = new(
        (game, option) =>
        {
            var steam = Steam.ForGame(game);
            Steam.RequireClientFor(option);
            var start = Steam.CreateLaunch(steam, game, option);
            return includeMenu =>
            {
                Steam.RequireClientFor(option);
                Steam.Launch(start, includeMenu);
            };
        },
        MenuLocalization.CheckPort, Installation.RememberGame,
        (game, source, log) => new BaseLocalization(game).Install(source, log),
        game => new HudLocalization(game).Install(),
        () => new MenuLocalization(), Steam.RequireClosed, MenuLocalization.Restore,
        game => new HudLocalization(game).Restore(),
        game => new BaseLocalization(game).Restore());
}

internal sealed class LocalizationWorkflow(LocalizationOperations operations, Action<string> log, Action<string> menuStatus)
{
    private IMenuSession? menu;
    internal bool HasMenu => menu is not null;
    internal string[] MenuPaths => menu?.Paths ?? [];

    internal async Task<bool> Launch(string game, string? source, Steam.LaunchOption option,
        Func<LaunchIssue, string, bool> confirm, Func<Task> baseInstalled, Action hudInstalled, Action<string> activity)
    {
        var launch = await Task.Run(() => operations.PrepareLaunch(game, option));
        await StopMenu();
        var includeMenu = true;
        try { await Task.Run(operations.CheckPort); }
        catch (InvalidOperationException ex)
        {
            if (!confirm(LaunchIssue.MenuPort, ex.Message)) return false;
            includeMenu = false;
        }

        await Task.Run(() => operations.RememberGame(game));
        activity("正在准备基础文本…");
        string? result;
        try { result = await Task.Run(() => operations.InstallBase(game, source, log)); }
        catch (Exception ex)
        {
            log($"基础文本：{ex.Message}");
            if (!confirm(LaunchIssue.BaseText, ex.Message)) return false;
            result = null;
        }
        if (result is not null)
        {
            log(result);
            await baseInstalled();
        }

        activity("正在准备赛中 HUD…");
        log(await Task.Run(() => operations.InstallHud(game)));
        hudInstalled();
        menuStatus(includeMenu ? "等待游戏页面" : "已跳过");
        try
        {
            if (includeMenu)
            {
                var session = menu = operations.CreateMenu();
                // Check ownership on the caller's context, after any queued stop/relaunch.
                IProgress<string> status = new Progress<string>(state =>
                {
                    if (menu == session) menuStatus(state);
                });
                session.Start(log, status.Report);
            }
            await Task.Run(() => launch(includeMenu));
        }
        catch
        {
            try { await StopMenu(); }
            catch (Exception ex) { log($"停止网页菜单：{ex.Message}"); }
            throw;
        }
        log($"已请求启动 RaceRoom · {option.Title}");
        return true;
    }

    internal async Task StopMenu()
    {
        if (menu is not { } active) return;
        menu = null;
        menuStatus("已停用");
        using (active) await active.Stop();
    }

    internal async Task Restore(Func<IEnumerable<string>> getGames)
    {
        await Task.Run(operations.RequireClosed);
        var errors = new List<string>();
        try { await StopMenu(); }
        catch (Exception ex) { errors.Add($"停止网页菜单：{ex.Message}"); }
        try { await Task.Run(operations.RestoreMenu); }
        catch (Exception ex) { errors.Add($"网页菜单：{ex.Message}"); }
        menuStatus(errors.Count == 0 ? "已停用" : "恢复失败");

        try
        {
            foreach (var game in await Task.Run(() => getGames().ToArray()))
            {
                await RestoreFile(game, "赛中 HUD", operations.RestoreHud);
                await RestoreFile(game, "基础文本", operations.RestoreBase);
            }
        }
        catch (Exception ex) { errors.Add(ex.Message); }
        if (errors.Count != 0) throw new IOException(string.Join(Environment.NewLine, errors));

        async Task RestoreFile(string game, string component, Func<string, string> restore)
        {
            // A newly started game invalidates the entire remaining operation.
            await Task.Run(operations.RequireClosed);
            try { log(await Task.Run(() => restore(game))); }
            catch (Exception ex) { errors.Add($"{game} · {component}：{ex.Message}"); }
        }
    }

    internal static void RestoreForUninstall(LocalizationOperations operations, Func<IEnumerable<string>> getGames)
    {
        // The synchronous uninstall entry point owns a thread-affine installer mutex.
        // Run the whole async chain without the WPF synchronization context.
        var workflow = new LocalizationWorkflow(operations, _ => { }, _ => { });
        Task.Run(() => workflow.Restore(getGames)).GetAwaiter().GetResult();
    }
}
