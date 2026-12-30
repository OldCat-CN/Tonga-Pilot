using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class LanRoomDetailPage : UserControl
{
    public LanRoomDetailPage(LanRoomDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnPageLoaded;
    }

    public LanRoomDetailViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e) => UpdateLeftColumnHeight();

    private void OnLeftColumnScrollerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateLeftColumnHeight();

    /// <summary>
    /// The left column stretches to the right card at normal window heights. A
    /// ScrollViewer measures its content with infinite height, so mirror its
    /// viewport into MinHeight after layout; taller natural content still wins
    /// and scrolls only the left column at small window heights or larger text.
    /// </summary>
    private void UpdateLeftColumnHeight()
    {
        var viewport = LeftColumnScroller.ViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
            return;
        if (Math.Abs(LeftColumn.MinHeight - viewport) > 0.5)
            LeftColumn.MinHeight = viewport;
    }
}
