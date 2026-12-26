using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace TongaPilot.Controls;

/// <summary>
/// Original Tonga-Pilot HUD plate/button chrome drawn as vector WinUI shapes.
/// It cuts the top-left and bottom-right corners, strokes the neon outline and
/// adds the inner hairline, bright corner brackets and accent side rails.
/// Content children are arranged inside Padding; the chrome stays behind them.
/// </summary>
public sealed class HudFrame : Grid
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(HudFrame), new PropertyMetadata(null, OnVisualChanged));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(HudFrame), new PropertyMetadata(null, OnVisualChanged));
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(HudFrame), new PropertyMetadata(1.0, OnVisualChanged));
    public static readonly DependencyProperty CutProperty = DependencyProperty.Register(
        nameof(Cut), typeof(double), typeof(HudFrame), new PropertyMetadata(16.0, OnVisualChanged));
    public static readonly DependencyProperty ShowDecorationsProperty = DependencyProperty.Register(
        nameof(ShowDecorations), typeof(bool), typeof(HudFrame), new PropertyMetadata(true, OnVisualChanged));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(HudFrame), new PropertyMetadata(null, OnVisualChanged));
    private readonly HudFrameChrome _chrome;
    private Size _lastSize;

    public HudFrame()
    {
        _chrome = new HudFrameChrome(this);
        Children.Add(_chrome);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public double Cut
    {
        get => (double)GetValue(CutProperty);
        set => SetValue(CutProperty, value);
    }

    public bool ShowDecorations
    {
        get => (bool)GetValue(ShowDecorationsProperty);
        set => SetValue(ShowDecorationsProperty, value);
    }

    public Brush? Accent
    {
        get => (Brush?)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    private static void OnVisualChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((HudFrame)sender).UpdateChrome();

    protected override Size MeasureOverride(Size availableSize)
    {
        var padding = Padding;
        var widthAvailable = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width - padding.Left - padding.Right);
        var heightAvailable = double.IsInfinity(availableSize.Height)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Height - padding.Top - padding.Bottom);
        var desiredWidth = 0.0;
        var desiredHeight = 0.0;
        _chrome.Measure(availableSize);
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _chrome))
                continue;
            child.Measure(new Size(widthAvailable, heightAvailable));
            desiredWidth = Math.Max(desiredWidth, child.DesiredSize.Width);
            desiredHeight = Math.Max(desiredHeight, child.DesiredSize.Height);
        }
        return new Size(
            desiredWidth + padding.Left + padding.Right,
            desiredHeight + padding.Top + padding.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var padding = Padding;
        var inner = new Rect(
            padding.Left,
            padding.Top,
            Math.Max(0, finalSize.Width - padding.Left - padding.Right),
            Math.Max(0, finalSize.Height - padding.Top - padding.Bottom));
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _chrome))
                continue;
            child.Arrange(inner);
        }
        _chrome.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        if (Math.Abs(finalSize.Width - _lastSize.Width) > 0.01 || Math.Abs(finalSize.Height - _lastSize.Height) > 0.01)
        {
            _lastSize = finalSize;
            UpdateChrome();
        }
        return finalSize;
    }

    private void UpdateChrome()
    {
        _chrome.Update(_lastSize.Width, _lastSize.Height, Cut, StrokeThickness, Fill, Stroke, ShowDecorations, Accent);
    }
}

internal sealed class HudFrameChrome : Grid
{
    private readonly HudFrame _owner;
    private readonly XamlPath _outline = new() { IsHitTestVisible = false };
    private readonly XamlPath _inner = new() { IsHitTestVisible = false };
    private readonly XamlPath _brackets = new() { IsHitTestVisible = false };
    private readonly XamlPath _rails = new() { IsHitTestVisible = false };

    public HudFrameChrome(HudFrame owner)
    {
        _owner = owner;
        IsHitTestVisible = false;
        Children.Add(_outline);
        Children.Add(_inner);
        Children.Add(_brackets);
        Children.Add(_rails);
    }

    public void Update(double width, double height, double requestedCut, double thickness, Brush? fill, Brush? stroke, bool decorations, Brush? accent = null)
    {
        if (width < 2 || height < 2)
            return;
        var cut = Math.Max(0, Math.Min(requestedCut, Math.Min(width, height) * 0.35));
        var right = width - 0.5;
        var bottom = height - 0.5;
        var outerPoints = cut > 0.25
            ? new[]
            {
                new Point(cut, 0.5), new Point(right, 0.5), new Point(right, bottom - cut),
                new Point(right - cut, bottom), new Point(0.5, bottom), new Point(0.5, cut)
            }
            : new[]
            {
                new Point(0.5, 0.5), new Point(right, 0.5), new Point(right, bottom),
                new Point(0.5, bottom)
            };
        _outline.Data = Polygon(outerPoints, closed: true);
        _outline.Fill = fill;
        // A zero thickness means no outline. This keeps transparent HUD buttons
        // truly borderless instead of silently promoting them to a 1 px frame.
        _outline.Stroke = thickness > 0 ? stroke : null;
        _outline.StrokeThickness = Math.Max(0, thickness);
        _outline.StrokeLineJoin = PenLineJoin.Miter;

        if (!decorations)
        {
            _inner.Visibility = Visibility.Collapsed;
            _brackets.Visibility = Visibility.Collapsed;
            _rails.Visibility = Visibility.Collapsed;
            return;
        }

        _inner.Visibility = Visibility.Visible;
        _brackets.Visibility = Visibility.Visible;
        _rails.Visibility = Visibility.Visible;
        var innerInset = 4.0;
        if (width > innerInset * 2 + 10 && height > innerInset * 2 + 10)
        {
            _inner.Data = Polygon(new[]
            {
                new Point(innerInset, innerInset), new Point(width - innerInset, innerInset),
                new Point(width - innerInset, height - innerInset), new Point(innerInset, height - innerInset)
            }, closed: true);
            _inner.Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(30, 0, 224, 244));
            _inner.StrokeThickness = 1;
            _inner.Fill = null;
        }
        else
        {
            _inner.Data = null;
        }

        var bracketLength = Math.Min(20, Math.Min(width, height) * 0.35);
        var bracketGeometry = new PathGeometry();
        AddLine(bracketGeometry, new Point(Math.Max(0.5, width - bracketLength), 0.5), new Point(right, 0.5));
        AddLine(bracketGeometry, new Point(right, 0.5), new Point(right, Math.Min(bottom, bracketLength)));
        AddLine(bracketGeometry, new Point(0.5, Math.Max(0.5, height - bracketLength)), new Point(0.5, bottom));
        AddLine(bracketGeometry, new Point(0.5, bottom), new Point(Math.Min(right, bracketLength), bottom));
        _brackets.Data = bracketGeometry;
        _brackets.Stroke = accent is SolidColorBrush accentSolid
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(210, accentSolid.Color.R, accentSolid.Color.G, accentSolid.Color.B))
            : new SolidColorBrush(Windows.UI.Color.FromArgb(210, 92, 234, 255));
        _brackets.StrokeThickness = 1;
        _brackets.Fill = null;

        var railGeometry = new PathGeometry();
        if (height > 60)
        {
            AddLine(railGeometry, new Point(0.5, height * 0.18), new Point(0.5, height * 0.38));
            AddLine(railGeometry, new Point(right, height * 0.62), new Point(right, height * 0.82));
        }
        _rails.Data = railGeometry;
        _rails.Stroke = accent is SolidColorBrush accentRail
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(130, accentRail.Color.R, accentRail.Color.G, accentRail.Color.B))
            : new SolidColorBrush(Windows.UI.Color.FromArgb(130, 0, 224, 244));
        _rails.StrokeThickness = 1;
        _rails.Fill = null;
    }

    private static PathGeometry Polygon(IReadOnlyList<Point> points, bool closed)
    {
        var figure = new PathFigure { StartPoint = points[0], IsClosed = closed, IsFilled = closed };
        for (var i = 1; i < points.Count; i++)
            figure.Segments.Add(new LineSegment { Point = points[i] });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static void AddLine(PathGeometry geometry, Point from, Point to)
    {
        var figure = new PathFigure { StartPoint = from, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new LineSegment { Point = to });
        geometry.Figures.Add(figure);
    }
}
