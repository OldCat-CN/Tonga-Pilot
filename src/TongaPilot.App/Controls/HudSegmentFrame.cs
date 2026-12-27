using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace TongaPilot.Controls;

/// <summary>
/// Which sides of a HUD segment are stroked. Normal split-button segments omit
/// the side that meets the shared divider; hover, pressed and disabled faces
/// use all sides so the active hit region closes on its own boundary.
/// </summary>
[Flags]
public enum HudSegmentEdges
{
    None = 0,
    Top = 1,
    Right = 2,
    Bottom = 4,
    Left = 8,
    All = Top | Right | Bottom | Left
}

/// <summary>
/// A chamfered HUD face that can cut either diagonal corner independently.
/// It is the launch split button's segment surface: no inner rectangle and no
/// shared static fill that would stack another alpha layer on hover.
/// </summary>
public sealed class HudSegmentFrame : Grid
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(HudSegmentFrame), new PropertyMetadata(null, OnVisualChanged));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(HudSegmentFrame), new PropertyMetadata(null, OnVisualChanged));
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(HudSegmentFrame), new PropertyMetadata(1.0, OnVisualChanged));
    public static readonly DependencyProperty CutTopLeftProperty = DependencyProperty.Register(
        nameof(CutTopLeft), typeof(double), typeof(HudSegmentFrame), new PropertyMetadata(0.0, OnVisualChanged));
    public static readonly DependencyProperty CutBottomRightProperty = DependencyProperty.Register(
        nameof(CutBottomRight), typeof(double), typeof(HudSegmentFrame), new PropertyMetadata(0.0, OnVisualChanged));
    public static readonly DependencyProperty OutlinedEdgesProperty = DependencyProperty.Register(
        nameof(OutlinedEdges), typeof(HudSegmentEdges), typeof(HudSegmentFrame),
        new PropertyMetadata(HudSegmentEdges.All, OnVisualChanged));

    private readonly XamlPath _fillShape = new() { IsHitTestVisible = false };
    private readonly XamlPath _strokeShape = new() { IsHitTestVisible = false };
    private Size _lastSize;

    public HudSegmentFrame()
    {
        IsHitTestVisible = false;
        Children.Add(_fillShape);
        Children.Add(_strokeShape);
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

    public HudSegmentEdges OutlinedEdges
    {
        get => (HudSegmentEdges)GetValue(OutlinedEdgesProperty);
        set => SetValue(OutlinedEdgesProperty, value);
    }

    private static void OnVisualChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((HudSegmentFrame)sender).UpdateGeometry();

    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        if (Math.Abs(finalSize.Width - _lastSize.Width) > 0.01 ||
            Math.Abs(finalSize.Height - _lastSize.Height) > 0.01)
        {
            _lastSize = finalSize;
            UpdateGeometry();
        }
        return arranged;
    }

    private void UpdateGeometry()
    {
        var width = _lastSize.Width;
        var height = _lastSize.Height;
        if (width < 2 || height < 2)
        {
            _fillShape.Data = null;
            _strokeShape.Data = null;
            return;
        }

        var maximumCut = Math.Min(width, height) * 0.35;
        var topLeftCut = Math.Clamp(CutTopLeft, 0, maximumCut);
        var bottomRightCut = Math.Clamp(CutBottomRight, 0, maximumCut);
        var left = 0.5;
        var top = 0.5;
        var right = width - 0.5;
        var bottom = height - 0.5;
        var start = topLeftCut > 0.25 ? new Point(topLeftCut, top) : new Point(left, top);
        var topRight = new Point(right, top);
        var rightBottom = bottomRightCut > 0.25
            ? new Point(right, bottom - bottomRightCut)
            : new Point(right, bottom);
        var bottomRight = bottomRightCut > 0.25
            ? new Point(right - bottomRightCut, bottom)
            : rightBottom;
        var bottomLeft = new Point(left, bottom);

        var boundary = new List<Point> { start, topRight };
        if (bottomRightCut > 0.25)
        {
            boundary.Add(rightBottom);
            boundary.Add(bottomRight);
        }
        else
        {
            boundary.Add(rightBottom);
        }
        boundary.Add(bottomLeft);
        if (topLeftCut > 0.25)
            boundary.Add(new Point(left, topLeftCut));

        _fillShape.Data = BuildFillGeometry(boundary);
        _fillShape.Fill = Fill;
        _fillShape.Stroke = null;
        _strokeShape.Data = BuildStrokeGeometry(
            OutlinedEdges,
            start,
            topRight,
            rightBottom,
            bottomRight,
            bottomLeft,
            topLeftCut,
            bottomRightCut > 0.25,
            boundary);
        _strokeShape.Fill = null;
        _strokeShape.Stroke = StrokeThickness > 0 ? Stroke : null;
        _strokeShape.StrokeThickness = Math.Max(0, StrokeThickness);
        _strokeShape.StrokeLineJoin = PenLineJoin.Miter;
    }

    private static PathGeometry BuildFillGeometry(IReadOnlyList<Point> boundary)
    {
        var figure = new PathFigure
        {
            StartPoint = boundary[0],
            IsClosed = true,
            IsFilled = true
        };
        for (var index = 1; index < boundary.Count; index++)
            figure.Segments.Add(new LineSegment { Point = boundary[index] });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static PathGeometry? BuildStrokeGeometry(
        HudSegmentEdges edges,
        Point start,
        Point topRight,
        Point rightBottom,
        Point bottomRight,
        Point bottomLeft,
        double topLeftCut,
        bool cutBottomRight,
        IReadOnlyList<Point> boundary)
    {
        if (edges == HudSegmentEdges.None)
            return null;

        if (edges == HudSegmentEdges.All)
        {
            var closed = new PathFigure
            {
                StartPoint = boundary[0],
                IsClosed = true,
                IsFilled = false
            };
            for (var index = 1; index < boundary.Count; index++)
                closed.Segments.Add(new LineSegment { Point = boundary[index] });
            var closedGeometry = new PathGeometry();
            closedGeometry.Figures.Add(closed);
            return closedGeometry;
        }

        var cutTopLeft = topLeftCut > 0.25;
        var sides = new List<(Point From, Point To)>[]
        {
            new() { (start, topRight) },
            cutBottomRight
                ? new List<(Point, Point)> { (topRight, rightBottom), (rightBottom, bottomRight) }
                : new List<(Point, Point)> { (topRight, rightBottom) },
            new() { (bottomRight, bottomLeft) },
            cutTopLeft
                ? new List<(Point, Point)> { (bottomLeft, new Point(0.5, topLeftCut)), (new Point(0.5, topLeftCut), start) }
                : new List<(Point, Point)> { (bottomLeft, start) }
        };

        static bool HasEdge(HudSegmentEdges value, int side) => side switch
        {
            0 => value.HasFlag(HudSegmentEdges.Top),
            1 => value.HasFlag(HudSegmentEdges.Right),
            2 => value.HasFlag(HudSegmentEdges.Bottom),
            _ => value.HasFlag(HudSegmentEdges.Left)
        };

        var geometry = new PathGeometry();
        for (var side = 0; side < sides.Length; side++)
        {
            if (!HasEdge(edges, side) || HasEdge(edges, (side + 3) % sides.Length))
                continue;

            var figure = new PathFigure
            {
                StartPoint = sides[side][0].From,
                IsClosed = false,
                IsFilled = false
            };
            var current = side;
            while (HasEdge(edges, current))
            {
                foreach (var segment in sides[current])
                    figure.Segments.Add(new LineSegment { Point = segment.To });
                current = (current + 1) % sides.Length;
            }
            geometry.Figures.Add(figure);
        }
        return geometry;
    }
}
