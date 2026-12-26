using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class SettingsPage : UserControl
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    private void OnShowPasswordChecked(object sender, RoutedEventArgs e) =>
        RconPasswordBox.PasswordRevealMode = PasswordRevealMode.Visible;

    private void OnShowPasswordUnchecked(object sender, RoutedEventArgs e) =>
        RconPasswordBox.PasswordRevealMode = PasswordRevealMode.Peek;

    private void OnDllPathLostFocus(object sender, RoutedEventArgs e) =>
        ViewModel.RefreshDllHashCommand.Execute(null);
}
