using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TongaPilot.ViewModels;
using Windows.System;

namespace TongaPilot.Views;

public sealed partial class LanBrowsePage : UserControl
{
    public LanBrowsePage(LanBrowseViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public LanBrowseViewModel ViewModel { get; }

    private void OnLanSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectedRow = LanList.SelectedItem as LanRowViewModel;

    private void OnLanDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedRow is not null)
            Execute(ViewModel.OpenDetailCommand);
    }

    private void OnLanListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || ViewModel.SelectedRow is null)
            return;
        Execute(ViewModel.OpenDetailCommand);
        e.Handled = true;
    }

    private void OnManualQueryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Execute(ViewModel.ManualQueryCommand);
        e.Handled = true;
    }

    private void OnManualDiscoveryClick(object sender, RoutedEventArgs e) =>
        ViewModel.SelectManualDiscovery();

    private void OnAutomaticDiscoveryClick(object sender, RoutedEventArgs e) =>
        ViewModel.SelectAutomaticDiscovery();

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
