using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class HostSettingsEditor : UserControl
{
    public HostSettingsEditor(HostSettingsViewModel viewModel, bool showRuntimeOptions = true)
    {
        ViewModel = viewModel;
        ShowRuntimeOptions = showRuntimeOptions;
        InitializeComponent();
    }

    public HostSettingsViewModel ViewModel { get; }
    public bool ShowRuntimeOptions { get; }
}
