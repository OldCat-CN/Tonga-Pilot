using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class ServerSettingsPage : UserControl
{
    public ServerSettingsPage(ServerSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        RulesBoard = new ServerRulesBoard(viewModel.Rules);
        RulesBoardHost.Content = RulesBoard;
        Loaded += OnPageLoaded;
    }

    public ServerSettingsViewModel ViewModel { get; }
    public ServerRulesBoard RulesBoard { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e) => QueueContentHeightUpdate();

    private void OnBoardScrollerSizeChanged(object sender, SizeChangedEventArgs e) => QueueContentHeightUpdate();

    private void QueueContentHeightUpdate() => DispatcherQueue.TryEnqueue(UpdateContentHeight);

    /// <summary>
    /// The board fills the visible page at normal window sizes. ScrollViewer
    /// measures with infinite height, so mirror its viewport height into
    /// MinHeight after layout; taller content still wins and scrolls at small
    /// window sizes or with enlarged text.
    /// </summary>
    private void UpdateContentHeight()
    {
        var viewport = BoardScroller.ViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
            return;
        if (Math.Abs(RulesBoardHost.MinHeight - viewport) > 0.5)
            RulesBoardHost.MinHeight = viewport;
    }
}
