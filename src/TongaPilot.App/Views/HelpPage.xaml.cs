using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class HelpPage : UserControl
{
    public HelpPage(HelpViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public HelpViewModel ViewModel { get; }
}
