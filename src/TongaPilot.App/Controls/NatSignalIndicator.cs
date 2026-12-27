using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TongaPilot.Application.Presentation;

namespace TongaPilot.Controls;

/// <summary>
/// Renders the server directory's NAT type as the original three-bar signal
/// cell instead of exposing its raw enumeration value.
/// </summary>
public sealed class NatSignalIndicator : Grid
{
    private const int BarCount = 3;
    private const double BarWidth = 4;
    private const double BarGap = 3;
    private const double MaxBarHeight = 20;
    private readonly Rectangle[] _bars = new Rectangle[BarCount];
    private readonly TextBlock _missing;

    public static readonly DependencyProperty NatTypeProperty = DependencyProperty.Register(
        nameof(NatType), typeof(int), typeof(NatSignalIndicator),
        new PropertyMetadata(-1, OnNatTypeChanged));

    public NatSignalIndicator()
    {
        Width = BarCount * BarWidth + (BarCount - 1) * BarGap;
        Height = MaxBarHeight;
        ColumnSpacing = BarGap;
        for (var index = 0; index < BarCount; index++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BarWidth) });
            var bar = new Rectangle
            {
                Width = BarWidth,
                Height = MaxBarHeight * (index + 1) / BarCount,
                VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed
            };
            SetColumn(bar, index);
            _bars[index] = bar;
            Children.Add(bar);
        }

        _missing = new TextBlock
        {
            Text = ServerNatPresentation.Missing,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaTextMutedBrush", out var muted) &&
            muted is Brush mutedBrush)
            _missing.Foreground = mutedBrush;
        SetColumnSpan(_missing, BarCount);
        Children.Add(_missing);
        UpdateSignal();
    }

    public int NatType
    {
        get => (int)GetValue(NatTypeProperty);
        set => SetValue(NatTypeProperty, value);
    }

    internal int VisibleBarCount => _bars.Count(bar => bar.Visibility == Visibility.Visible);
    internal bool ShowsMissing => _missing.Visibility == Visibility.Visible;
    internal Brush? BarBrush => _bars[0].Fill;

    private static void OnNatTypeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((NatSignalIndicator)sender).UpdateSignal();

    private void UpdateSignal()
    {
        var signal = ServerNatPresentation.For(NatType);
        _missing.Visibility = signal is null ? Visibility.Visible : Visibility.Collapsed;
        var brush = signal is null ? null : ResolveToneBrush(signal.Tone);
        for (var index = 0; index < _bars.Length; index++)
        {
            var bar = _bars[index];
            var visible = signal is not null && index < signal.Bars;
            bar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                bar.Fill = brush;
        }
    }

    private static Brush? ResolveToneBrush(ServerBadgeTone tone)
    {
        var key = tone switch
        {
            ServerBadgeTone.Success => "TongaSuccessBrush",
            ServerBadgeTone.Warning => "TongaWarningBrush",
            ServerBadgeTone.Danger => "TongaErrorBrush",
            _ => "TongaTextMutedBrush"
        };
        return Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : null;
    }
}
