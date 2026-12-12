using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;

namespace R3eZh;

public partial class AboutWindow : Window
{
    internal AboutWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        VersionText.Text = $"v{Installation.Version}";
        Releases.NavigateUri = new Uri(Updater.Project + "/releases");
    }

    private void CopyGroup(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Group.Text);
            ((System.Windows.Controls.Button)sender).Content = "已复制";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "暂时无法访问剪贴板，请稍后重试。", Installation.Name);
        }
    }

    private void Navigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { using var process = Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(this, ex.Message, Installation.Name); }
    }
}
