using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class OnlineRoomDetailPage : UserControl
{
    public OnlineRoomDetailPage(OnlineRoomDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public OnlineRoomDetailViewModel ViewModel { get; }
}
