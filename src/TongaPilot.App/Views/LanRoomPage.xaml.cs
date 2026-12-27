using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class LanRoomPage : UserControl
{
    public LanRoomPage(LanRoomViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ParametersHost.Content = new RoomParameterCard(viewModel.Parameters);
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host,
            showRuntimeOptions: false, showIdentityOptions: false);
        RosterHost.Content = new PlayerRosterPanel(viewModel.Roster);
    }

    public LanRoomViewModel ViewModel { get; }
}
