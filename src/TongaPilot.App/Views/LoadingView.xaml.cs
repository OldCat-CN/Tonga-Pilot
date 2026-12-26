using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Core;
using Windows.Foundation;

namespace TongaPilot.Views;

public sealed partial class LoadingView : UserControl
{
    private const int AnimationCycleMs = 1500;
    private DispatcherQueueTimer? _timer;
    private long _animationStart;

    public LoadingView()
    {
        InitializeComponent();
        SubtitleText.Text = LauncherLocalization.T("Battlefield V 私有服务器启动器");
        LoadingTextBlock.Text = LauncherLocalization.T("正在加载启动器...");
        VersionText.Text = LauncherVersion.Current.Display;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void UpdateAnimationForTest(long elapsedMs) => UpdateAnimation(elapsedMs);

    public void StopAnimation()
    {
        if (_timer is null)
            return;
        _timer.Tick -= OnTick;
        _timer.Stop();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _animationStart = Environment.TickCount64;
        _timer ??= DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(40);
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
        UpdateAnimation(0);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_timer is null)
            return;
        _timer.Tick -= OnTick;
        _timer.Stop();
    }

    private void OnTick(DispatcherQueueTimer sender, object args) =>
        UpdateAnimation(Environment.TickCount64 - _animationStart);

    private void UpdateAnimation(long elapsedMs)
    {
        var cycle = elapsedMs <= 0 ? 0 : elapsedMs % AnimationCycleMs;
        var phase = cycle / (double)AnimationCycleMs;
        UpdateSpinner(phase);
        var scanner = 0.5 - 0.5 * Math.Cos(phase * Math.PI * 2d);
        const double left = 38, right = 522, segment = 98;
        var segmentLeft = left + (right - left - segment) * scanner;
        var segmentRight = segmentLeft + segment;
        GlowLine.X1 = MidLine.X1 = CoreLine.X1 = segmentLeft;
        GlowLine.X2 = MidLine.X2 = CoreLine.X2 = segmentRight;
    }

    private void UpdateSpinner(double phase)
    {
        const double cx = 159, cy = 161, radius = 10.5;
        var startAngle = -90d + phase * 360d;
        var endAngle = startAngle + 262d;
        var startRadians = startAngle * Math.PI / 180d;
        var endRadians = endAngle * Math.PI / 180d;
        var start = new Point(cx + radius * Math.Cos(startRadians), cy + radius * Math.Sin(startRadians));
        var end = new Point(cx + radius * Math.Cos(endRadians), cy + radius * Math.Sin(endRadians));
        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            IsLargeArc = true,
            SweepDirection = SweepDirection.Clockwise
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        SpinnerArc.Data = geometry;
    }
}
