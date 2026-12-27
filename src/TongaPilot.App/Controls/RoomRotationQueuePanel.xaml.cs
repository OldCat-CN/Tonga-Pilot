using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Controls;

public sealed partial class RoomRotationQueuePanel : UserControl
{
    public RoomRotationQueuePanel(RoomRotationQueueViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public RoomRotationQueueViewModel ViewModel { get; }
}
