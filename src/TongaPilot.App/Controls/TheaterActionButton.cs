using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TongaPilot.Controls;

/// <summary>
/// Main-menu theater action button. Its pointer-over face is a second
/// chamfered HudFrame in the template, so the whole button changes without
/// introducing a rectangular overlay inside the padded content area.
/// </summary>
public sealed class TheaterActionButton : Button
{
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.Register(
        nameof(HoverBackground), typeof(Brush), typeof(TheaterActionButton), new PropertyMetadata(null));

    public static readonly DependencyProperty HoverBorderBrushProperty = DependencyProperty.Register(
        nameof(HoverBorderBrush), typeof(Brush), typeof(TheaterActionButton), new PropertyMetadata(null));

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
}
