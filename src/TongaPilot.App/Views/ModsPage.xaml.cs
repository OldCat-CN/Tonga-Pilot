using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class ModsPage : UserControl
{
    public ModsPage(ModsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ModsViewModel ViewModel { get; }
}
