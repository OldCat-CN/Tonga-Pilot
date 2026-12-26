using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TongaPilot.ViewModels;
using Windows.System;

namespace TongaPilot.Views;

public sealed partial class ConsolePage : UserControl
{
    public ConsolePage(ConsoleViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Loaded += (_, _) => ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public ConsoleViewModel ViewModel { get; }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ConsoleViewModel.LogText))
            return;
        LogBox.SelectionStart = LogBox.Text.Length;
    }

    private void OnCommandKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        if (ViewModel.SendCommand.CanExecute(null))
            ViewModel.SendCommand.Execute(null);
        e.Handled = true;
    }
}
