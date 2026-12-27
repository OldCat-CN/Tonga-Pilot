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
        ParametersHost.Content = new RoomParameterCard(new RoomControlParameterViewModel(viewModel.Host.Context, online: false, draftHost: viewModel.Host));
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host);
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
    }

    public LanHostViewModel ViewModel { get; }
}
