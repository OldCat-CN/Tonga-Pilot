using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TongaPilot.ViewModels;
using Windows.System;

namespace TongaPilot.Views;

public sealed partial class OnlineServersPage : UserControl
{
    public OnlineServersPage(OnlineServersViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public OnlineServersViewModel ViewModel { get; }

    private void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Execute(ViewModel.SearchCommand);
        e.Handled = true;
    }

    private void OnServerItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ServerRowViewModel row)
            _ = ViewModel.OpenServerAsync(row);
    }

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
