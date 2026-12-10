using System.Windows;

namespace R3eZh;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        try
        {
            switch (args.Args)
            {
                case ["--install-from-setup", var destination]:
                    Installation.Install(destination);
                    Shutdown();
                    return;
                case ["--uninstall"]:
                    if (MessageBox.Show("卸载前将恢复已登记的 RaceRoom 汉化。继续卸载？", Installation.Name,
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        Installation.StartUninstall();
                    Shutdown();
                    return;
                case ["--finish-uninstall", var old] when int.TryParse(old, out var pid):
                    Installation.FinishUninstall(pid);
                    MessageBox.Show("R3E 汉化工具已卸载。", Installation.Name);
                    Shutdown();
                    return;
                case ["--uninstall-installed"] when Installation.Official:
                    if (MessageBox.Show("恢复游戏并卸载 R3E 汉化工具？", Installation.Name,
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        Installation.FinishUninstall(null);
                    Shutdown();
                    return;
                case ["--native-update", var prior, var target, var source, var hash] when int.TryParse(prior, out var updatePid):
                    Updater.ApplyHelper(updatePid, target, source, hash);
                    Shutdown();
                    return;
#if LEGACY_PYTHON_UPGRADE
                case ["--update-helper", var legacyPrior, var legacyTarget, var legacySource, var legacyHash]
                    when int.TryParse(legacyPrior, out var legacyPid):
                    Updater.ApplyLegacyHelper(legacyPid, legacyTarget, legacySource, legacyHash);
                    Shutdown();
                    return;
#else
                case ["--update-helper", ..]:
                    throw new InvalidOperationException("请退出旧版工具，到 GitHub 发布页下载安装包 R3E-ZH-Tool-Setup.exe，然后覆盖安装。");
#endif
                case ["--cleanup-update-helper", var directory]:
                    Installation.ScheduleTempCleanup(directory);
                    if (Installation.IsInstalled) Installation.Register(Installation.Current);
                    break;
            }

            MainWindow = new MainWindow();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Installation.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
