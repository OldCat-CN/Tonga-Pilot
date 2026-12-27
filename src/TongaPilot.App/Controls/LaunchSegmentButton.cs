using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TongaPilot.Controls;

/// <summary>
/// One hit region of the start page's split launch button. The template draws
/// hover, pressed and disabled faces inside that region's own chamfered
/// outline, so the main action and the launch-method menu respond separately.
/// </summary>
public sealed class LaunchSegmentButton : Button
{
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.Register(
        nameof(HoverBackground), typeof(Brush), typeof(LaunchSegmentButton), new PropertyMetadata(null));

    public static readonly DependencyProperty HoverBorderBrushProperty = DependencyProperty.Register(
        nameof(HoverBorderBrush), typeof(Brush), typeof(LaunchSegmentButton), new PropertyMetadata(null));

    public static readonly DependencyProperty CutTopLeftProperty = DependencyProperty.Register(
        nameof(CutTopLeft), typeof(double), typeof(LaunchSegmentButton), new PropertyMetadata(0.0));

    public static readonly DependencyProperty CutBottomRightProperty = DependencyProperty.Register(
        nameof(CutBottomRight), typeof(double), typeof(LaunchSegmentButton), new PropertyMetadata(0.0));

    public static readonly DependencyProperty NormalOutlinedEdgesProperty = DependencyProperty.Register(
        nameof(NormalOutlinedEdges), typeof(HudSegmentEdges), typeof(LaunchSegmentButton),
        new PropertyMetadata(HudSegmentEdges.All));

    public Brush? HoverBackground
    {
        get => (Brush?)GetValue(HoverBackgroundProperty);
        set => SetValue(HoverBackgroundProperty, value);
    }

    public Brush? HoverBorderBrush
    {
        get => (Brush?)GetValue(HoverBorderBrushProperty);
        set => SetValue(HoverBorderBrushProperty, value);
    }

    public double CutTopLeft
    {
        get => (double)GetValue(CutTopLeftProperty);
        set => SetValue(CutTopLeftProperty, value);
    }

    public double CutBottomRight
    {
        get => (double)GetValue(CutBottomRightProperty);
        set => SetValue(CutBottomRightProperty, value);
    }

    public HudSegmentEdges NormalOutlinedEdges
    {
        get => (HudSegmentEdges)GetValue(NormalOutlinedEdgesProperty);
        set => SetValue(NormalOutlinedEdgesProperty, value);
    }
}
