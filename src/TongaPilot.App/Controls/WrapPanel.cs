using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace TongaPilot.Controls;

/// <summary>
/// Minimal horizontal wrap panel for HUD action rows. The WinUI StackPanel does
/// not wrap, while the original launcher wrapped button rows at narrow widths.
/// </summary>
public sealed class WrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing), typeof(double), typeof(WrapPanel),
        new PropertyMetadata(0.0, OnSpacingChanged));
    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing), typeof(double), typeof(WrapPanel),
        new PropertyMetadata(0.0, OnSpacingChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((WrapPanel)sender).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        var lineLimit = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width);
        var usedWidth = 0.0;
        var lineHeight = 0.0;
        var resultWidth = 0.0;
        var resultHeight = 0.0;

        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var desired = child.DesiredSize;
            var gap = usedWidth > 0 ? HorizontalSpacing : 0;
            if (usedWidth > 0 && usedWidth + gap + desired.Width > lineLimit + 0.01)
            {
                resultWidth = Math.Max(resultWidth, usedWidth);
                resultHeight += lineHeight + VerticalSpacing;
                usedWidth = 0;
                lineHeight = 0;
                gap = 0;
            }
            usedWidth += gap + desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }

        resultWidth = Math.Max(resultWidth, usedWidth);
        resultHeight += lineHeight;
        return new Size(resultWidth, resultHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var lineLimit = Math.Max(0, finalSize.Width);
        var lines = new List<(List<UIElement> Children, double Height)>();
        var line = new List<UIElement>();
        var usedWidth = 0.0;
        var lineHeight = 0.0;
        foreach (var child in Children)
        {
            var desired = child.DesiredSize;
            var gap = line.Count > 0 ? HorizontalSpacing : 0;
            if (line.Count > 0 && usedWidth + gap + desired.Width > lineLimit + 0.01)
            {
                lines.Add((line, lineHeight));
                line = new List<UIElement>();
                usedWidth = 0;
                lineHeight = 0;
                gap = 0;
            }
            line.Add(child);
            usedWidth += gap + desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }
        if (line.Count > 0)
            lines.Add((line, lineHeight));

        var y = 0.0;
        foreach (var (children, height) in lines)
        {
            var x = 0.0;
            foreach (var child in children)
            {
                var desired = child.DesiredSize;
                child.Arrange(new Rect(x, y, desired.Width, height));
                x += desired.Width + HorizontalSpacing;
            }
            y += height + VerticalSpacing;
        }
        return finalSize;
    }
}
