using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TongaPilot.Controls;

/// <summary>
/// Shared LAN share-code button used beside the Console action and in the
/// LAN browse/control action rows.
/// </summary>
public sealed partial class CopyShareCodeAction : UserControl
{
    private ICommand? _observedCommand;

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(CopyShareCodeAction),
        new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(CopyShareCodeAction), new PropertyMetadata(string.Empty));

    public CopyShareCodeAction()
    {
        InitializeComponent();
        BindCommand(Command);
        CopyButton.IsEnabledChanged += OnCopyButtonIsEnabledChanged;
        ApplyEnabledAppearance();
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    internal bool CopyButtonEnabled => CopyButton.IsEnabled;
    internal Brush? CopyIconBrush => CopyShareCodeIcon.Foreground;
    internal Brush? CopyLabelBrush => CopyShareCodeLabel.Foreground;

    private static void OnCommandChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is CopyShareCodeAction action && action.CopyButton is not null)
            action.BindCommand((ICommand?)e.NewValue);
    }

    private void OnCopyButtonIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        ApplyEnabledAppearance();

    private void BindCommand(ICommand? command)
    {
        if (_observedCommand is not null)
            _observedCommand.CanExecuteChanged -= OnCommandCanExecuteChanged;
        _observedCommand = command;
        CopyButton.Command = command;
        if (_observedCommand is not null)
            _observedCommand.CanExecuteChanged += OnCommandCanExecuteChanged;
        ApplyEnabledAppearance();
    }

    private void OnCommandCanExecuteChanged(object? sender, EventArgs e) => ApplyEnabledAppearance();

    private void ApplyEnabledAppearance()
    {
        var enabled = CopyButton.IsEnabled;
        if (ResourceBrush(enabled ? "TongaAccentBrush" : "TongaDisabledTextBrush") is { } iconBrush)
            CopyShareCodeIcon.Foreground = iconBrush;
        if (ResourceBrush(enabled ? "TongaTextPrimaryBrush" : "TongaDisabledTextBrush") is { } labelBrush)
            CopyShareCodeLabel.Foreground = labelBrush;
    }

    private static Brush? ResourceBrush(string key)
    {
        if (Microsoft.UI.Xaml.Application.Current is null ||
            !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value))
        {
            return null;
        }

        return value as Brush;
    }
}
