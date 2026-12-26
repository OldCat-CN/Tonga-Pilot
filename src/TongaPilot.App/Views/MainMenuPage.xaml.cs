using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class MainMenuPage : UserControl
{
    public MainMenuPage(MainMenuViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public MainMenuViewModel ViewModel { get; }
}
