using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class ServerSettingsPage : UserControl
{
    public ServerSettingsPage(ServerSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
    }

    public ServerSettingsViewModel ViewModel { get; }
}
