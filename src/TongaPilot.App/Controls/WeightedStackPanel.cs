using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace TongaPilot.Controls;

/// <summary>
/// Vertical stack that gives leftover height to its children by weight while
/// preserving each child's natural minimum height. The server-rules board uses
/// it to keep its two category sections inside a full-height column aligned
/// without clipping wrapped labels at narrow widths.
/// </summary>
public sealed class WeightedStackPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(WeightedStackPanel),
        new PropertyMetadata(0.0, OnLayoutChanged));
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached(
        "Weight", typeof(double), typeof(WeightedStackPanel),
        new PropertyMetadata(1.0, OnLayoutChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static double GetWeight(DependencyObject element) =>
        (double)element.GetValue(WeightProperty);

    public static void SetWeight(DependencyObject element, double value) =>
        element.SetValue(WeightProperty, value);

    private static void OnLayoutChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is WeightedStackPanel panel)
        {
            panel.InvalidateMeasure();
            return;
        }
        if (sender is UIElement child && VisualTreeHelper.GetParent(child) is Panel parent)
            parent.InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return new Size(0, 0);

        var spacing = Math.Max(0, Spacing);
        var gaps = spacing * (Children.Count - 1);
        var width = availableSize.Width;
        var natural = 0.0;
        var widest = 0.0;
        var weights = new double[Children.Count];
        var totalWeight = 0.0;
        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            child.Measure(new Size(width, double.PositiveInfinity));
            natural += child.DesiredSize.Height;
            widest = Math.Max(widest, child.DesiredSize.Width);
            weights[index] = Math.Max(0.0001, GetWeight(child));
            totalWeight += weights[index];
        }

        if (!double.IsInfinity(availableSize.Height) && availableSize.Height > natural + gaps)
        {
            var extra = availableSize.Height - natural - gaps;
            for (var index = 0; index < Children.Count; index++)
                natural += extra * weights[index] / totalWeight;
        }

        return new Size(
            double.IsInfinity(width) ? widest : width,
            natural + gaps);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        var spacing = Math.Max(0, Spacing);
        var gaps = spacing * (Children.Count - 1);
        var heights = new double[Children.Count];
        var weights = new double[Children.Count];
        var totalWeight = 0.0;
        var natural = 0.0;
        for (var index = 0; index < Children.Count; index++)
        {
            heights[index] = Math.Max(0, Children[index].DesiredSize.Height);
            natural += heights[index];
            weights[index] = Math.Max(0.0001, GetWeight(Children[index]));
            totalWeight += weights[index];
        }

        var extra = Math.Max(0, finalSize.Height - gaps - natural);
        var y = 0.0;
        for (var index = 0; index < Children.Count; index++)
        {
            var height = heights[index] + (extra > 0 ? extra * weights[index] / totalWeight : 0);
            Children[index].Arrange(new Rect(0, y, Math.Max(0, finalSize.Width), height));
            y += height + spacing;
        }
        return finalSize;
    }
}
