using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class ModsPage : UserControl
{
    private const double HintMinimumWidth = 220;
    private const double HeaderColumnSpacing = 14;

    public ModsPage(ModsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ModsViewModel ViewModel { get; }

    private void ModsHeaderRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Let the status use the width the hint does not need, so a single-line
        // status is not wrapped by a fixed cap. Keep room for the hint and wrap
        // only when the window is too narrow for a one-line status.
        ModsStatusArea.MaxWidth = Math.Max(
            ModsStatusArea.MinWidth,
            e.NewSize.Width - HintMinimumWidth - HeaderColumnSpacing);
    }

    private void ManagedModsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        ViewModel.CommitDraggedOrder();
    }

    private void PendingModsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        ViewModel.CommitDraggedPendingOrder();
    }
}
