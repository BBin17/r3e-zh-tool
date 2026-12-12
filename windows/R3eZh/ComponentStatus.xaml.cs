using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace R3eZh;

public partial class ComponentStatus : UserControl
{
    public ComponentStatus() => InitializeComponent();

    public string Title { get => Heading.Text; set => Heading.Text = value; }
    public Geometry Icon { get => Symbol.Data; set => Symbol.Data = value; }

    internal void ShowStatus(string status, string? detail = null)
    {
        var ready = status is "已汉化" or "已安装" or "已应用";
        Label.Text = status;
        Count.Text = detail is null ? "" : $"  ·  {detail}";
        Check.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        State.SetResourceReference(ForegroundProperty, ready ? "InkBrush" : "MutedBrush");
        State.ToolTip = status + Count.Text;
    }
}
