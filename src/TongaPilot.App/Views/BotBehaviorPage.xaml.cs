using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class BotBehaviorPage : UserControl
{
    public BotBehaviorPage(BotBehaviorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public BotBehaviorViewModel ViewModel { get; }
}
