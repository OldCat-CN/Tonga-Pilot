using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class HostSettingsEditor : UserControl
{
    public HostSettingsEditor(HostSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public HostSettingsViewModel ViewModel { get; }
}
