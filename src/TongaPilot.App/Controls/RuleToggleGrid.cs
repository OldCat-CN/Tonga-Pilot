using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace TongaPilot.Controls;

/// <summary>
/// Equal-row grid for compact boolean rule controls. It shows two columns when
/// each column has enough room and falls back to one column at narrow widths;
/// the final item of an odd two-column list spans the full row. Rows share the
/// available height without letting labels drop below their measured height.
/// </summary>
public sealed class RuleToggleGrid : Panel
{
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(RuleToggleGrid),
        new PropertyMetadata(2, OnLayoutChanged));
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(
        nameof(MinColumnWidth), typeof(double), typeof(RuleToggleGrid),
        new PropertyMetadata(160.0, OnLayoutChanged));
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing), typeof(double), typeof(RuleToggleGrid),
        new PropertyMetadata(0.0, OnLayoutChanged));
    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing), typeof(double), typeof(RuleToggleGrid),
        new PropertyMetadata(0.0, OnLayoutChanged));

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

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

    private static void OnLayoutChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((RuleToggleGrid)sender).InvalidateMeasure();

    private int ResolveColumns(double width)
    {
        var maxColumns = Math.Max(1, MaxColumns);
        if (maxColumns == 1)
            return 1;
        if (double.IsInfinity(width) || double.IsNaN(width))
            return maxColumns;
        var minimum = Math.Max(1, MinColumnWidth);
        var spacing = Math.Max(0, HorizontalSpacing);
        var fit = (int)Math.Floor((width + spacing) / (minimum + spacing));
        return Math.Clamp(fit, 1, maxColumns);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return new Size(0, 0);

        var columns = ResolveColumns(availableSize.Width);
        var rows = (int)Math.Ceiling(Children.Count / (double)columns);
        var horizontalSpacing = Math.Max(0, HorizontalSpacing);
        var verticalSpacing = Math.Max(0, VerticalSpacing);
        var cellWidth = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, (availableSize.Width - horizontalSpacing * (columns - 1)) / columns);
        var widest = 0.0;
        var tallest = 0.0;
        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            var spansLastRow = columns == 2 && index == Children.Count - 1 && Children.Count % 2 == 1;
            var width = spansLastRow && !double.IsInfinity(availableSize.Width)
                ? availableSize.Width
                : cellWidth;
            child.Measure(new Size(width, double.PositiveInfinity));
            widest = Math.Max(widest, child.DesiredSize.Width);
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }

        var verticalGaps = verticalSpacing * Math.Max(0, rows - 1);
        if (!double.IsInfinity(availableSize.Height))
            tallest = Math.Max(tallest, (availableSize.Height - verticalGaps) / rows);

        return new Size(
            double.IsInfinity(availableSize.Width)
                ? widest * columns + horizontalSpacing * (columns - 1)
                : availableSize.Width,
            Math.Max(0, tallest * rows + verticalGaps));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        var columns = ResolveColumns(finalSize.Width);
        var rows = (int)Math.Ceiling(Children.Count / (double)columns);
        var horizontalSpacing = Math.Max(0, HorizontalSpacing);
        var verticalSpacing = Math.Max(0, VerticalSpacing);
        var cellWidth = Math.Max(0, (finalSize.Width - horizontalSpacing * (columns - 1)) / columns);
        var rowHeight = Math.Max(0, (finalSize.Height - verticalSpacing * (rows - 1)) / rows);
        for (var index = 0; index < Children.Count; index++)
        {
            var row = index / columns;
            var column = index % columns;
            var spansLastRow = columns == 2 && index == Children.Count - 1 && Children.Count % 2 == 1;
            var x = spansLastRow ? 0 : column * (cellWidth + horizontalSpacing);
            var width = spansLastRow
                ? finalSize.Width
                : cellWidth;
            Children[index].Arrange(new Rect(
                x,
                row * (rowHeight + verticalSpacing),
                width,
                rowHeight));
        }
        return finalSize;
    }
}
