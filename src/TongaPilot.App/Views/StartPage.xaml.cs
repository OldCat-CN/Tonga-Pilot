using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class StartPage : UserControl
{
    public StartPage(StartPageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public StartPageViewModel ViewModel { get; }

    private void OnLaunchClick(SplitButton sender, SplitButtonClickEventArgs args) => Execute(ViewModel.StartCommand);

    private void OnSteamMenuClick(object sender, RoutedEventArgs e) => Execute(ViewModel.SelectSteamCommand);

    private void OnEaMenuClick(object sender, RoutedEventArgs e) => Execute(ViewModel.SelectEaCommand);

    private void OnCustomMenuClick(object sender, RoutedEventArgs e) => Execute(ViewModel.SelectCustomCommand);

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
