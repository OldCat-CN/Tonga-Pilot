using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class RoomParameterCard : UserControl
{
    public RoomParameterCard(RoomControlParameterViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public RoomControlParameterViewModel ViewModel { get; }
}
