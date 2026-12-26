using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class LanRoomDetailPage : UserControl
{
    public LanRoomDetailPage(LanRoomDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public LanRoomDetailViewModel ViewModel { get; }
}
