using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using TongaPilot.Controls;
using TongaPilot.ViewModels;

namespace TongaPilot.Views;

public sealed partial class LanHostPage : UserControl
{
    private const double SingleRowFooterThreshold = 560;
    private bool? _compactActionFooter;

    public LanHostPage(LanHostViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ParametersHost.Content = new RoomParameterCard(new RoomControlParameterViewModel(viewModel.Host.Context, online: false, draftHost: viewModel.Host));
        HostEditorHost.Content = new HostSettingsEditor(viewModel.Host,
            additionalFlag: CreateCrossSubnetOption(viewModel));
        RulesHost.Content = new ServerRulesPanel(viewModel.Rules);
        Loaded += OnPageLoaded;
        ActionFooter.SizeChanged += OnActionFooterSizeChanged;
    }

    public LanHostViewModel ViewModel { get; }

    private static CheckBox CreateCrossSubnetOption(LanHostViewModel viewModel)
    {
        var option = new CheckBox
        {
            Name = "AllowCrossSubnetQueriesCheckBox",
            MinHeight = 32
        };
        option.SetBinding(ContentControl.ContentProperty, new Binding
        {
            Source = viewModel,
            Path = new PropertyPath(nameof(LanHostViewModel.AllowCrossSubnetQueriesLabel)),
            Mode = BindingMode.OneWay
        });
        option.SetBinding(ToggleButton.IsCheckedProperty, new Binding
        {
            Source = viewModel,
            Path = new PropertyPath(nameof(LanHostViewModel.AllowCrossSubnetQueries)),
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        option.SetBinding(ToolTipService.ToolTipProperty, new Binding
        {
            Source = viewModel,
            Path = new PropertyPath(nameof(LanHostViewModel.AllowCrossSubnetQueriesTooltip)),
            Mode = BindingMode.OneWay
        });
        option.SetBinding(Control.IsEnabledProperty, new Binding
        {
            Source = viewModel,
            Path = new PropertyPath(nameof(LanHostViewModel.CanToggleCrossSubnetQueries)),
            Mode = BindingMode.OneWay
        });
        return option;
    }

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
