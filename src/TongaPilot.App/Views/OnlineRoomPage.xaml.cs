using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class OnlineRoomPage : UserControl
{
    private const double CompactRoundActionsThreshold = 550;
    private const double ToolHintVisibilityThreshold = 500;
    private bool? _compactRoundActions;
    private bool? _showToolHints;

    public OnlineRoomPage(OnlineRoomViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        var parameterCard = new RoomParameterCard(viewModel.Parameters);
        parameterCard.SetFooter(new RoomRotationQueuePanel(viewModel.RotationQueue));
        ParametersHost.Content = parameterCard;
        RosterHost.Content = new PlayerRosterPanel(viewModel.Roster);
        Loaded += OnPageLoaded;
        PageScroller.SizeChanged += OnPageScrollerSizeChanged;
        RoomControlContent.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, OnRoomControlVisibilityChanged);
        RoundActionsGrid.SizeChanged += OnRoundActionsSizeChanged;
        RoomToolsGrid.SizeChanged += OnRoomToolsSizeChanged;
    }

    public OnlineRoomViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        UpdateContentHeight();
        ApplyRoundActionsLayout(RoundActionsGrid.ActualWidth);
        ApplyToolHintVisibility(RoomToolsGrid.ActualWidth);
    }

    private void OnPageScrollerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateContentHeight();

    private void OnRoomControlVisibilityChanged(DependencyObject sender, DependencyProperty dp) =>
        UpdateContentHeight();

    private void UpdateContentHeight()
    {
        if (RoomControlContent.Visibility != Visibility.Visible)
        {
            RoomControlContent.MinHeight = 0;
            RosterCard.MaxHeight = double.PositiveInfinity;
            return;
        }
        var viewportHeight = PageScroller.ViewportHeight;
        if (viewportHeight <= 0 || PageTitleRow.ActualHeight <= 0)
            return;
        var padding = OnlineRoomPageRoot.Padding;
        var available = viewportHeight - padding.Top - padding.Bottom -
            PageTitleRow.ActualHeight - RoomControlContent.Margin.Top - 1;
        var target = Math.Max(0, available);
        if (Math.Abs(RoomControlContent.MinHeight - target) > 0.5)
            RoomControlContent.MinHeight = target;
        if (Math.Abs(RosterCard.MaxHeight - target) > 0.5)
            RosterCard.MaxHeight = target;
    }

    private void OnRoundActionsSizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyRoundActionsLayout(e.NewSize.Width);

    private void OnRoomToolsSizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyToolHintVisibility(e.NewSize.Width);

    private void ApplyToolHintVisibility(double width)
    {
        if (width <= 0)
            return;
        var show = width >= ToolHintVisibilityThreshold;
        if (_showToolHints == show)
            return;
        _showToolHints = show;
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ServerSettingsHintText.Visibility = visibility;
        BotBehaviorHintText.Visibility = visibility;
        ConsoleHintText.Visibility = visibility;
    }

    /// <summary>
    /// Keeps the three room commands on one row when the card is wide enough.
    /// At narrower widths Save / Game Mode and Maps share the first row and the
    /// primary Start button occupies a full-width second row, preventing long
    /// localized labels from being clipped.
    /// </summary>
    private void ApplyRoundActionsLayout(double width)
    {
        if (width <= 0)
            return;
        var compact = width < CompactRoundActionsThreshold;
        if (_compactRoundActions == compact)
            return;
        _compactRoundActions = compact;

        RoundActionColumn0.Width = new GridLength(1, GridUnitType.Star);
        RoundActionColumn1.Width = new GridLength(1, GridUnitType.Star);
        RoundActionColumn2.Width = compact
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        Grid.SetRow(SaveDefaultsButton, 0);
        Grid.SetColumn(SaveDefaultsButton, 0);
        Grid.SetColumnSpan(SaveDefaultsButton, 1);
        Grid.SetRow(RotationButton, 0);
        Grid.SetColumn(RotationButton, 1);
        Grid.SetColumnSpan(RotationButton, 1);
        Grid.SetRow(StartNextRoundButton, compact ? 1 : 0);
        Grid.SetColumn(StartNextRoundButton, compact ? 0 : 2);
        Grid.SetColumnSpan(StartNextRoundButton, compact ? 2 : 1);
    }
}
