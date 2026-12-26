using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class OnlineHostPage : UserControl
{
    public OnlineHostPage(OnlineHostViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host);
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
    }

    public OnlineHostViewModel ViewModel { get; }
}
