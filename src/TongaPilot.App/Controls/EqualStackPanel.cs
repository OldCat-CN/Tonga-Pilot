using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace TongaPilot.Controls;

/// <summary>
/// Vertical stack whose children share the available height equally. The Bot
/// behavior board uses it so columns with 6, 5 or 4 cards all end on the same
/// baseline while keeping every card's content at its natural minimum height.
/// </summary>
public sealed class EqualStackPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(EqualStackPanel),
        new PropertyMetadata(0.0, OnSpacingChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((EqualStackPanel)sender).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return new Size(0, 0);

        var width = availableSize.Width;
        var height = availableSize.Height;
        var count = Children.Count;
        var gaps = Math.Max(0, Spacing) * (count - 1);
        var widest = 0.0;
        var tallest = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            widest = Math.Max(widest, child.DesiredSize.Width);
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }

        // ScrollViewer measures with infinite height. Returning the natural
        // height there lets the page grow and scroll instead of clipping text.
        // A finite constraint distributes the fill height during measure as
        // well, so panels outside a scroller behave identically.
        if (!double.IsInfinity(height))
            tallest = Math.Max(tallest, (height - gaps) / count);

        return new Size(double.IsInfinity(width) ? widest : width, tallest * count + gaps);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        var count = Children.Count;
        var gaps = Math.Max(0, Spacing) * (count - 1);
        var itemHeight = Math.Max(0, (finalSize.Height - gaps) / count);
        var y = 0.0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(0, y, finalSize.Width, itemHeight));
            y += itemHeight + Math.Max(0, Spacing);
        }
        return finalSize;
    }
}
