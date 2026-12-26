using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class LanHostPage : UserControl
{
    public LanHostPage(LanHostViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host);
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
    }

    public LanHostViewModel ViewModel { get; }
}
