using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class ServerRulesPanel : UserControl
{
    public ServerRulesPanel(ServerRulesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ServerRulesViewModel ViewModel { get; }
}
