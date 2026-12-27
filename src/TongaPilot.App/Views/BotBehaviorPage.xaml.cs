using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class BotBehaviorPage : UserControl
{
    public BotBehaviorPage(BotBehaviorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnPageLoaded;
    }

    public BotBehaviorViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e) => QueueContentHeightUpdate();

    private void OnScrollerSizeChanged(object sender, SizeChangedEventArgs e) => QueueContentHeightUpdate();

    private void QueueContentHeightUpdate() => DispatcherQueue.TryEnqueue(UpdateContentHeight);

    /// <summary>
    /// The comparison board must fill the visible page at normal window sizes
    /// without forcing a scroll. ScrollViewer measures with infinite height, so mirror
    /// its viewport height into MinHeight after layout; taller content still wins
    /// and scrolls at small window sizes or with enlarged text.
    /// </summary>
    private void UpdateContentHeight()
    {
        var viewport = PageScroller.ViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
            return;
        if (Math.Abs(PageContent.MinHeight - viewport) > 0.5)
            PageContent.MinHeight = viewport;
    }
}
