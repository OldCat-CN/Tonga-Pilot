using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class MainMenuPage : UserControl
{
    // At 1250 DIP the bold English "Browse LAN Matches" title still fits on one
    // line; narrow windows stack the theaters before that column gets too tight.
    private const double CompactLayoutThreshold = 1250;
    private bool? _compactLayout;

    public MainMenuPage(MainMenuViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnPageLoaded;
        SizeChanged += OnPageSizeChanged;
    }

    public MainMenuViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e) => ApplyResponsiveLayout(ActualWidth);

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout(e.NewSize.Width);

    /// <summary>
    /// Keeps the two theaters side by side at the normal desktop width. Below the
    /// compact threshold the lanes stack in reading order and the page scrolls
    /// vertically, instead of squeezing titles and actions into two narrow columns.
    /// </summary>
    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0)
            return;
        var compact = width < CompactLayoutThreshold;
        if (_compactLayout == compact)
            return;
        _compactLayout = compact;

        Grid.SetColumn(LanTheaterFrame, compact ? 0 : 1);
        Grid.SetRow(LanTheaterFrame, compact ? 1 : 0);
        OnlineColumn.Width = new GridLength(compact ? 1 : 1.19, GridUnitType.Star);
        LanColumn.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        TheaterGrid.ColumnSpacing = compact ? 0 : 14;
        TheaterGrid.RowSpacing = compact ? 14 : 0;
        OnlineTheaterFrame.MinHeight = compact ? 0 : 620;
        LanTheaterFrame.MinHeight = compact ? 0 : 620;
        ToolsFrame.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Stretch;
    }
}
