using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TongaPilot.Controls;

/// <summary>
/// One hit region of the start page's split launch button. The template draws
/// only the active hover and pressed fills; the shared continuous outer frame
/// and the disabled face live behind both hit regions, so the outer outline is
/// never split between the two segments.
/// </summary>
public sealed class LaunchSegmentButton : Button
{
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.Register(
        nameof(HoverBackground), typeof(Brush), typeof(LaunchSegmentButton), new PropertyMetadata(null));

    public static readonly DependencyProperty CutTopLeftProperty = DependencyProperty.Register(
        nameof(CutTopLeft), typeof(double), typeof(LaunchSegmentButton), new PropertyMetadata(0.0));

    public static readonly DependencyProperty CutBottomRightProperty = DependencyProperty.Register(
        nameof(CutBottomRight), typeof(double), typeof(LaunchSegmentButton), new PropertyMetadata(0.0));

    public Brush? HoverBackground
    {
        get => (Brush?)GetValue(HoverBackgroundProperty);
        set => SetValue(HoverBackgroundProperty, value);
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

}
