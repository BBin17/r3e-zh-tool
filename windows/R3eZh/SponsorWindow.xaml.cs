using System.Windows;

namespace R3eZh;

public partial class SponsorWindow : Window
{
    internal SponsorWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => CloseButton.Focus();
    }
}
