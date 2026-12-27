using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class OnlineHostPage : UserControl
{
    private const double SingleRowFooterThreshold = 560;
    private bool? _compactActionFooter;

    public OnlineHostPage(OnlineHostViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ParametersHost.Content = new RoomParameterCard(new RoomControlParameterViewModel(viewModel.Host.Context, online: true, draftHost: viewModel.Host));
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host);
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
        Loaded += OnPageLoaded;
        ActionFooter.SizeChanged += OnActionFooterSizeChanged;
    }

    public OnlineHostViewModel ViewModel { get; }

    private void OnPageLoaded(object sender, RoutedEventArgs e) => ApplyActionFooterLayout(ActionFooter.ActualWidth);

    private void OnActionFooterSizeChanged(object sender, SizeChangedEventArgs e) => ApplyActionFooterLayout(e.NewSize.Width);

    /// <summary>
    /// Keeps the status and the natural-width action buttons on one row when the
    /// card is wide enough. Narrow windows stack the buttons below the status so
    /// longer English labels never squeeze or clip the message.
    /// </summary>
    private void ApplyActionFooterLayout(double width)
    {
        if (width <= 0)
            return;
        var compact = width < SingleRowFooterThreshold;
        if (_compactActionFooter == compact)
            return;
        _compactActionFooter = compact;

        Grid.SetRow(ActionButtonsHost, compact ? 1 : 0);
        Grid.SetColumn(ActionButtonsHost, compact ? 0 : 1);
        Grid.SetColumnSpan(ActionButtonsHost, compact ? 2 : 1);
        Grid.SetColumnSpan(ActionStatusHost, compact ? 2 : 1);
        ActionFooterGrid.ColumnSpacing = compact ? 0 : 16;
        ActionFooterGrid.RowSpacing = compact ? 10 : 0;
        ActionButtonsHost.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Center;
    }
}
