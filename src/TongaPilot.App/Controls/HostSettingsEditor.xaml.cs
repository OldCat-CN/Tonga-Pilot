using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class HostSettingsEditor : UserControl
{
    public HostSettingsEditor(HostSettingsViewModel viewModel, bool showRuntimeOptions = true,
        bool showIdentityOptions = true)
    {
        ViewModel = viewModel;
        ShowRuntimeOptions = showRuntimeOptions;
        ShowIdentityOptions = showIdentityOptions;
        InitializeComponent();
    }

    public HostSettingsViewModel ViewModel { get; }
    public bool ShowRuntimeOptions { get; }
    public bool ShowIdentityOptions { get; }
}
