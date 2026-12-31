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

    private void ManagedModsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        ViewModel.CommitDraggedOrder();
    }
}
