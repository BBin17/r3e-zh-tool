using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace R3eZh;

public partial class MainWindow : Window
{
    private string? game;
    private string? translation;
    private MenuLocalization? menu;
    private Updater.Release? pendingUpdate;
    private string gameBuild = "未读取";
    private string gameVersion = "未读取";
    private bool busy;
    private bool exitReady;
    private string basicStatus = "待检测";
    private string hudStatus = "待检测";
    private string menuStatus = "未启用";
    private string? loggedGame;
    private bool launchModeLoaded;
    private bool light;
    private string? translationCount;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"{Installation.Name} v{Installation.Version}";
        VersionText.Text = $"v{Installation.Version}";
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => SetTitleIcon(System.Windows.Media.VisualTreeHelper.GetDpi(this));
        DpiChanged += (_, e) => SetTitleIcon(e.NewDpi);
        StateChanged += (_, _) =>
        {
            MaximizeIcon.Data = (System.Windows.Media.Geometry)FindResource(
                WindowState == WindowState.Maximized ? "Icon.shrink" : "Icon.max");
        };
        Loaded += async (_, _) =>
        {
            try { translation = Installation.ReadPreference(); }
            catch (Exception ex) { Log($"无法读取上次选择的译文：{ex.Message}"); }
            SetTranslationLabel();
            LoadLaunchMode();
            await Run("正在检测 RaceRoom…", () => Detect(null));
            if (Installation.Official && !busy) await CheckUpdate(false);
        };
    }

    private void SetTitleIcon(DpiScale dpi)
    {
        // WPF otherwise stretches the first 16 px ICO frame in the title bar.
        if (Icon is BitmapFrame { Decoder: { } decoder })
            TitleIcon.Source = decoder.Frames.MinBy(frame => Math.Abs(frame.PixelWidth - TitleIcon.Width * dpi.DpiScaleX));
    }

    private void ThemeClick(object sender, RoutedEventArgs e)
    {
        light = !light;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri(System.Windows.Navigation.BaseUriHelper.GetBaseUri(this), light ? "Light.xaml" : "Dark.xaml")
        };
        ThemeIcon.Data = (System.Windows.Media.Geometry)FindResource(light ? "Icon.moon" : "Icon.sun");
        ThemeButton.ToolTip = light ? "切换到深色外观" : "切换到浅色外观";
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void FitArtwork(object sender, SizeChangedEventArgs e)
    {
        // The car occupies the right 60% of the drawing. Keep its nose clear of the controls.
        var available = Hero.ActualWidth - HeroContent.Margin.Left - LaunchActions.ActualWidth - 23;
        var width = Math.Min(available / 0.602, Hero.ActualHeight * 3.34);
        Artwork.Height = Math.Max(1, Math.Round(width / 3));
        Artwork.Width = Artwork.Height * 3;
    }

    private async Task Detect(string? path)
    {
        game = path ?? await Task.Run(() =>
        {
            var paths = Steam.FindGames().ToArray();
            return paths.FirstOrDefault(item => File.Exists(Path.Combine(item, Steam.LocalizationPath))) ?? paths.FirstOrDefault();
        });
        GamePath.Text = game ?? "尚未选择";
        gameBuild = gameVersion = "未读取";
        FileDetails.Text = "";
        translationCount = null;
        Backup.Visibility = Visibility.Collapsed;
        if (game is null)
        {
            GameStatus.Text = "未检测到 RaceRoom";
            FileDetails.Text = "请确认游戏已通过 Steam 安装，或手动选择目录。";
            GameFilesToggle.IsChecked = true;
            basicStatus = "等待选择游戏";
            hudStatus = "待检测";
            RefreshComponents();
            return;
        }
        var selected = game;
        GameStatus.Text = "已检测到 RaceRoom";
        await ReadBaseStatus(selected);
        try { hudStatus = await Task.Run(() => new HudLocalization(selected).Status()); }
        catch (Exception ex) { hudStatus = "读取失败"; Log($"赛中 HUD：{ex.Message}"); }
        RefreshComponents();
    }

    private async Task ReadBaseStatus(string selected)
    {
        try
        {
            var (state, exeVersion) = await Task.Run(() =>
                (new BaseLocalization(selected).Inspect(), Steam.ExeVersion(selected)));
            gameBuild = state.Build ?? "未读取";
            gameVersion = exeVersion ?? "未读取";
            basicStatus = state.Patched ? "已汉化" : "未安装";
            translationCount = !state.Patched ? null : state.Matched is int count
                ? $"匹配 {count:N0} 条" : $"含中文 {state.Cjk:N0} 条";
            Backup.Visibility = state.CanRestore ? Visibility.Visible : Visibility.Collapsed;
            var size = state.Size >= 1L << 20 ? $"{state.Size / (double)(1L << 20):F2} MB" : $"{state.Size / 1024.0:F0} KB";
            FileDetails.Text = $"Build {state.Build ?? "—"}  |  RRRE64 {exeVersion ?? "—"}    " +
                $"原文 {state.Pairs:N0}    含中文 {state.Cjk:N0}    备份 {state.Backups:N0}    大小 {size}";
            if (state.Patched && !state.CanRestore) Log("未找到匹配的基础文本原版备份。");
            if (!string.Equals(loggedGame, selected, StringComparison.OrdinalIgnoreCase))
            {
                loggedGame = selected;
                Log($"游戏目录：{selected}");
                Log($"Localization.jca：{state.Size:N0} 字节，中文条目 {state.Cjk:N0}");
            }
        }
        catch (Exception ex)
        {
            basicStatus = "读取失败";
            translationCount = null;
            Backup.Visibility = Visibility.Collapsed;
            FileDetails.Text = "基础文本读取失败，请检查游戏目录，或打开「操作日志」查看原因。";
            Log($"基础文本：{ex.Message}");
        }
    }

    private void RefreshComponents()
    {
        BasicStatus.ShowStatus(basicStatus, basicStatus == "已汉化" ? translationCount : null);
        MenuStatus.ShowStatus(menuStatus == "未启用" && game is not null ? "随游戏启动" : menuStatus);
        HudStatus.ShowStatus(hudStatus);
    }

    private void SetTranslationLabel() => TranslationPath.Text = translation is null ? "内置译文" : Path.GetFileName(translation);

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => Log(message));
            return;
        }
        OperationLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        OperationLog.ScrollToEnd();
    }

    private async Task Run(string message, Func<Task> action, bool showError = true)
    {
        if (busy) return;
        SetBusy(true);
        Activity.Text = message;
        try
        {
            await action();
            Activity.Text = "就绪";
        }
        catch (Exception ex)
        {
            Activity.Text = ex.Message;
            Log(ex.Message);
            if (showError) MessageBox.Show(this, ex.Message, Installation.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        LaunchButton.IsEnabled = RestoreButton.IsEnabled = !value && game is not null;
        GameFiles.IsEnabled = LaunchModeBox.IsEnabled = UpdateButton.IsEnabled = !value;
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = value;
    }

    private async void DetectClick(object sender, RoutedEventArgs e) =>
        await Run("正在检测 RaceRoom…", () => Detect(null));

    private async void BrowseGameClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择 RaceRoom 安装目录", Multiselect = false };
        if (game is not null) picker.InitialDirectory = game;
        if (picker.ShowDialog(this) != true) return;
        await Run("正在读取游戏目录…", () =>
        {
            var selected = Steam.Normalize(picker.FolderName);
            if (selected is null || !File.Exists(Path.Combine(selected, Steam.LocalizationPath)))
                throw new DirectoryNotFoundException("所选目录中找不到 RaceRoom 的 Localization.jca。");
            return Detect(selected);
        });
    }

    private async void BrowseTranslationsClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "选择基础文本译文", CheckFileExists = true,
            Filter = "译文包或 CSV|*.r3ezh;*.csv" };
        if (picker.ShowDialog(this) != true) return;
        await Run("正在检查译文…", async () =>
        {
            var path = picker.FileName;
            await Task.Run(() =>
            {
                var source = Assets.LoadTranslations(path);
                Assets.ParseTranslations(source.Bytes, source.Signed);
                Installation.SetPreference(path);
            });
            translation = path;
            SetTranslationLabel();
            Log("已保存译文表选择，下次一键汉化时应用。");
        });
    }

    private async void DefaultTranslationsClick(object sender, RoutedEventArgs e)
    {
        await Run("正在恢复默认译文…", async () =>
        {
            await Task.Run(() => Installation.SetPreference(null));
            translation = null;
            SetTranslationLabel();
        });
    }

    private async void OpenBackupsClick(object sender, RoutedEventArgs e)
    {
        await Run("正在打开备份…", () =>
        {
            if (game is null) throw new InvalidOperationException("请先选择游戏目录。");
            var folder = FileOps.Direct(new BaseLocalization(game).BackupPath);
            Directory.CreateDirectory(folder);
            OpenShell(folder);
            return Task.CompletedTask;
        });
    }

    private async void ShortcutClick(object sender, RoutedEventArgs e)
    {
        await Run("正在创建快捷方式…", () =>
        {
            Installation.Shortcut(Installation.DesktopLink, Installation.Current);
            Log("已创建桌面快捷方式。");
            return Task.CompletedTask;
        });
    }

    private void LoadLaunchMode()
    {
        LaunchModeBox.ItemsSource = Steam.LaunchOptions;
        try { LaunchModeBox.SelectedValue = Installation.ReadLaunchMode(); }
        catch (Exception ex)
        {
            LaunchModeBox.SelectedValue = Steam.LaunchMode.SteamDefault;
            Log($"无法读取启动模式：{ex.Message}");
        }
        launchModeLoaded = true;
    }

    private void LaunchModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!launchModeLoaded || LaunchModeBox.SelectedItem is not Steam.LaunchOption option) return;
        try { Installation.SetLaunchMode(option.Mode); }
        catch (Exception ex) { Log($"无法保存启动模式：{ex.Message}"); }
    }

    private Steam.LaunchOption? ChooseLaunchOption()
    {
        var option = LaunchModeBox.SelectedItem as Steam.LaunchOption ?? Steam.LaunchOptions[0];
        if (option.Mode != Steam.LaunchMode.Ask) return option;

        var picker = new LaunchModeWindow(this);
        return picker.ShowDialog() == true ? picker.SelectedOption : null;
    }

    private async void LaunchClick(object sender, RoutedEventArgs e)
    {
        if (game is not { } selected || ChooseLaunchOption() is not { } option) return;
        await Run("正在准备 RaceRoom 汉化…", async () =>
        {
            var start = await Task.Run(() =>
            {
                var steam = Steam.ForGame(selected);
                Steam.RequireClientFor(option);
                return Steam.CreateLaunch(steam, selected, option);
            });
            var includeMenu = true;
            await StopMenu();
            try { await Task.Run(MenuLocalization.CheckPort); }
            catch (InvalidOperationException ex)
            {
                if (MessageBox.Show(this, $"{ex.Message}\n\n跳过网页菜单，继续准备基础文本和 HUD？",
                    Installation.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                includeMenu = false;
            }

            await Task.Run(() => Installation.RememberGame(selected));
            try
            {
                Activity.Text = "正在准备基础文本…";
                var source = translation;
                var outcome = await Task.Run(() => new BaseLocalization(selected).Install(source, Log));
                Log(outcome);
                await ReadBaseStatus(selected);
                RefreshComponents();
            }
            catch (Exception ex)
            {
                Log($"基础文本：{ex.Message}");
                basicStatus = "准备失败";
                RefreshComponents();
                if (MessageBox.Show(this, $"{ex.Message}\n\n保留当前基础文本，继续准备菜单和 HUD？",
                    Installation.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }
            Activity.Text = "正在准备赛中 HUD…";
            Log(await Task.Run(() => new HudLocalization(selected).Install()));
            hudStatus = "已安装";
            RefreshComponents();
            try
            {
                menuStatus = includeMenu ? "等待游戏页面" : "已跳过";
                RefreshComponents();
                if (includeMenu)
                {
                    var session = menu = new MenuLocalization();
                    session.Start(Log, state => _ = Dispatcher.InvokeAsync(() =>
                    {
                        if (menu != session) return;
                        menuStatus = state;
                        RefreshComponents();
                    }));
                }
                await Task.Run(() =>
                {
                    Steam.RequireClientFor(option);
                    Steam.Launch(start, includeMenu);
                });
                Log($"已请求启动 RaceRoom · {option.Title}");
            }
            catch
            {
                await StopMenu();
                throw;
            }
        });
    }

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (game is not { } selected || MessageBox.Show(this, "恢复所选 RaceRoom 安装的原版文本和 HUD？",
            Installation.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        await Run("正在恢复原版…", async () =>
        {
            Steam.RequireClosed();
            await StopMenu();
            await Task.Run(MenuLocalization.Restore);
            menuStatus = "已停用";
            var errors = new List<string>();
            foreach (var restore in new Func<string>[] { () => new HudLocalization(selected).Restore(),
                () => new BaseLocalization(selected).Restore() })
            {
                try { Log(await Task.Run(restore)); }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            await Detect(selected);
            if (errors.Count > 0) throw new IOException(string.Join(Environment.NewLine, errors));
        });
    }

    private async Task StopMenu()
    {
        if (menu is null) return;
        var active = menu;
        menu = null;
        menuStatus = "已停用";
        RefreshComponents();
        try { await active.Stop(); }
        finally { active.Dispose(); }
    }

    private async void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (pendingUpdate is { } release)
        {
            if (MessageBox.Show(this, $"更新至 {release.Tag}？\n\n{TrimNotes(release.Notes)}", Installation.Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await Run("正在下载并验证签名…", async () =>
            {
                var staged = await Updater.Download(release, percent => _ = Dispatcher.InvokeAsync(() =>
                {
                    Progress.IsIndeterminate = false;
                    Progress.Value = percent;
                }));
                await StopMenu();
                Updater.StartHelper(staged.Directory, staged.Hash);
                // The watcher may already have exited. Avoid calling Close inside OnClosing.
                exitReady = true;
                _ = Dispatcher.InvokeAsync(Close);
            });
            return;
        }
        await CheckUpdate(true);
    }

    private static string TrimNotes(string notes) => notes.Length <= 650 ? notes : notes[..650] + "…";

    private async Task CheckUpdate(bool manual)
    {
        if (!Installation.Official)
        {
            if (manual)
            {
                UpdateStatus.Text = "预览版";
                Log("WPF 预览版使用独立安装目录。正式版发布说明可在项目主页查看。");
            }
            return;
        }
        await Run("正在检查更新…", async () =>
        {
            UpdateStatus.Text = "正在检查";
            try { pendingUpdate = await Updater.Check(); }
            catch
            {
                UpdateStatus.Text = "检查失败";
                throw;
            }
            UpdateStatus.Text = pendingUpdate is null ? "未发现新版本" : "发现新版本";
            UpdateLabel.Text = pendingUpdate is null ? "检查更新" : $"下载更新 {pendingUpdate.Tag}";
            if (pendingUpdate is not null) Log($"发现新版本 {pendingUpdate.Tag}。");
            else if (manual) Log("未发现新版本。");
        }, showError: manual);
    }

    private string VersionDetails =>
        $"工具版本：{Installation.Version}\nSteam 构建：{gameBuild}\n游戏程序版本：{gameVersion}";

    private void DiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var paths = string.Join("、", menu?.Paths ?? []);
        Copy($"R3E 汉化工具诊断\n{VersionDetails}\n基础文本：{basicStatus}\n网页菜单：{menuStatus}    赛中 HUD：{hudStatus}\n菜单页面：{paths}", "已复制诊断。");
    }

    private void FeedbackClick(object sender, RoutedEventArgs e)
    {
        var paths = string.Join("、", menu?.Paths ?? []);
        Copy($"R3E 网页菜单漏翻反馈\n{VersionDetails}\n网页菜单：{menuStatus}\n页面：{paths}\n漏翻文字：\n操作步骤：",
            "已复制漏翻反馈。");
    }

    private void Copy(string text, string status)
    {
        try { Clipboard.SetText(text); Activity.Text = status; }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "暂时无法访问剪贴板，请稍后重试。", Installation.Name);
        }
    }

    private void HelpClick(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "选择 Steam 里的 RaceRoom 安装目录。退出游戏后点「一键汉化并启动」。\n\n" +
        "工具会备份原文件、准备基础文本和赛中 HUD，再通过 Steam 启动游戏。游玩时保持工具开启，网页菜单会自动应用译文。\n\n" +
        "退出游戏后可点「恢复原版」。若原版备份无法匹配，请在 Steam 中验证游戏文件完整性。",
        "使用说明", MessageBoxButton.OK, MessageBoxImage.Information);

    private void SponsorClick(object sender, RoutedEventArgs e) => new SponsorWindow(this).ShowDialog();

    private void AboutClick(object sender, RoutedEventArgs e) => new AboutWindow(this).ShowDialog();

    private static void OpenShell(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!exitReady && (busy || menu is not null))
        {
            e.Cancel = true;
            if (!busy)
            {
                SetBusy(true);
                await StopMenu();
                // The watcher may already have exited. Avoid calling Close inside OnClosing.
                exitReady = true;
                _ = Dispatcher.InvokeAsync(Close);
            }
        }
        base.OnClosing(e);
    }
}
