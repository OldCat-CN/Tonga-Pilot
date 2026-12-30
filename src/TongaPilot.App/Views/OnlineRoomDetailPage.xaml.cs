using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class OnlineRoomDetailPage : UserControl
{
    private const double CompactRosterThreshold = 1180;
    private bool? _compactRoster;

    public OnlineRoomDetailPage(OnlineRoomDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnPageLoaded;
        SizeChanged += OnPageSizeChanged;
    }

    public OnlineRoomDetailViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        ApplyRosterLayout(ActualWidth);
        UpdateLeftColumnHeight();
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e) => ApplyRosterLayout(e.NewSize.Width);

    private void OnLeftColumnScrollerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateLeftColumnHeight();

    /// <summary>
    /// The parameter and roster cards fill the right rule card's height at
    /// normal window sizes. A ScrollViewer measures with infinite height, so
    /// mirror its viewport into MinHeight after layout; taller natural content
    /// still wins and scrolls only the left column at small heights.
    /// </summary>
    private void UpdateLeftColumnHeight()
    {
        var viewport = LeftColumnScroller.ViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
            return;
        if (Math.Abs(LeftColumn.MinHeight - viewport) > 0.5)
            LeftColumn.MinHeight = viewport;
    }

    /// <summary>
    /// The normal-width layout keeps four names per row pair visible at once.
    /// Narrow windows switch to one name column per team inside a bounded
    /// scroller instead of truncating most names in four very narrow columns.
    /// </summary>
    private void ApplyRosterLayout(double width)
    {
        if (width <= 0)
            return;
        var compact = width < CompactRosterThreshold;
        if (_compactRoster == compact)
            return;
        _compactRoster = compact;
        RosterWideGrid.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        RosterCompactScroller.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }
}
