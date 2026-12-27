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

    private void OnPageLoaded(object sender, RoutedEventArgs e) => ApplyRosterLayout(ActualWidth);

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e) => ApplyRosterLayout(e.NewSize.Width);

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
