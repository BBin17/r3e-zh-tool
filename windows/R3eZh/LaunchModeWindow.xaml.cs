using System.Windows;

namespace R3eZh;

public partial class LaunchModeWindow : Window
{
    internal LaunchModeWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        Modes.ItemsSource = Steam.LaunchOptions.Where(option => option.Folder is not null);
        Modes.SelectedIndex = 0;
        Loaded += (_, _) => Modes.Focus();
    }

    internal Steam.LaunchOption? SelectedOption => Modes.SelectedItem as Steam.LaunchOption;

    private void LaunchClick(object sender, RoutedEventArgs e)
    {
        if (SelectedOption is not null) DialogResult = true;
    }
}
