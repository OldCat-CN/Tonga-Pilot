using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class ServerRulesBoard : UserControl
{
    public ServerRulesBoard(ServerRulesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ServerRulesViewModel ViewModel { get; }
}
