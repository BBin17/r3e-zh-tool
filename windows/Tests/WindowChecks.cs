using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace R3eZh;

internal static class WindowChecks
{
    // Only the preview can run this smoke test. Leave all user preferences unchanged.
    internal static void Run()
    {
        if (Installation.Official) throw new InvalidOperationException("Run the UI check on a preview build.");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();
                bool checkedWindow = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += (_, _) =>
                {
                    if (app.MainWindow is not MainWindow window || !window.IsLoaded ||
                        !window.UpdateButton.IsEnabled || window.Activity.Text != "就绪") return;
                    timer.Stop();
                    try
                    {
                        if (window.LaunchModeBox.Items.Count != 6 || window.VersionText.Text != $"v{Installation.Version}" ||
                            window.Artwork.Source is null || window.TitleIcon.Source is null)
                            throw new InvalidOperationException("Window resources or launch modes missing.");
                        var before = window.ThemeButton.ToolTip;
                        window.ThemeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (Equals(before, window.ThemeButton.ToolTip)) throw new InvalidOperationException("Theme toggle failed.");
                        window.ThemeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        window.UpdateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (window.UpdateStatus.Text != "预览版") throw new InvalidOperationException("Preview updater was enabled.");
                        checkedWindow = true;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { window.Close(); }
                };
                timer.Start();
                if (app.Run() != 0 || !checkedWindow) failure ??= new Exception("Window check did not finish.");
            }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30))) throw new TimeoutException("WPF startup timed out.");
        if (failure != null) throw new Exception("Window smoke test failed", failure);
        Console.WriteLine("PASS WPF startup, version, artwork, six launch modes, theme, preview update and close");
    }
}
