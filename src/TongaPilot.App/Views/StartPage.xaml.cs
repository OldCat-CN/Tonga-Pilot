using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TongaPilot.Controls;
using TongaPilot.Core;
using TongaPilot.ViewModels;
using Windows.System;

namespace TongaPilot.Views;

public sealed partial class StartPage : UserControl
{
    public StartPage(StartPageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public StartPageViewModel ViewModel { get; }

    private async void OnUpdateNotesLinkRequested(object? sender, ReleaseNotesLinkRequestedEventArgs e)
    {
        await ViewModel.Update.OpenNotesLinkAsync(e.Uri.AbsoluteUri);
    }

    private void OnLaunchClick(object sender, RoutedEventArgs e) => Execute(ViewModel.StartCommand);

    private void OnLaunchMenuClick(object sender, RoutedEventArgs e)
    {
        SyncLaunchMethodOptions();
        if (sender is Button { Flyout: Flyout flyout } button)
            flyout.ShowAt(button);
    }

    private void OnSteamMethodOptionClick(object sender, RoutedEventArgs e) =>
        ChooseMethod(ViewModel.SelectSteamCommand);

    private void OnEaMethodOptionClick(object sender, RoutedEventArgs e) =>
        ChooseMethod(ViewModel.SelectEaCommand);

    private void OnCustomMethodOptionClick(object sender, RoutedEventArgs e)
    {
        if (TryApplyCustomLaunchMethod())
            HideLaunchMethodFlyout();
        else
            SyncLaunchMethodOptions();
    }

    private void OnCustomUriPopupKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        if (TryApplyCustomLaunchMethod())
            HideLaunchMethodFlyout();
        else
            SyncLaunchMethodOptions();
    }

    private void OnLaunchMethodFlyoutClosed(object? sender, object e)
    {
        SyncLaunchMethodOptions();
        var uri = BfvLaunchOptions.NormalizeCustomUri(ViewModel.CustomLaunchUri);
        if (BfvLaunchOptions.IsValidCustomUri(uri))
        {
            ViewModel.CustomLaunchUri = uri;
            Execute(ViewModel.SaveCustomUriCommand);
        }
    }

    private void ChooseMethod(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
            HideLaunchMethodFlyout();
        }
        else
        {
            SyncLaunchMethodOptions();
        }
    }

    private bool TryApplyCustomLaunchMethod()
    {
        if (!ViewModel.SelectCustomCommand.CanExecute(null) ||
            !BfvLaunchOptions.IsValidCustomUri(BfvLaunchOptions.NormalizeCustomUri(ViewModel.CustomLaunchUri)))
        {
            CustomLaunchUriPopupBox.Focus(FocusState.Programmatic);
            return false;
        }
        Execute(ViewModel.SelectCustomCommand);
        return true;
    }

    private void SyncLaunchMethodOptions()
    {
        SteamMethodOption.IsChecked = ViewModel.IsSteamSelected;
        EaMethodOption.IsChecked = ViewModel.IsEaSelected;
        CustomMethodOption.IsChecked = ViewModel.IsCustomSelected;
    }

    private void HideLaunchMethodFlyout()
    {
        if (LaunchMenuButton.Flyout is Flyout flyout)
            flyout.Hide();
    }

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
