using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class RotationPage : UserControl
{
    public RotationPage(RotationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public RotationViewModel ViewModel { get; }
}
