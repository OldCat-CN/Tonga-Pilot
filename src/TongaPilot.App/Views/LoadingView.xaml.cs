using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Core;
using Windows.Foundation;

namespace TongaPilot.Views;

public sealed partial class LoadingView : UserControl
{
    public LoadingView()
    {
        InitializeComponent();
        SpinnerArc.Data = CreateSpinnerArcGeometry();
        SubtitleText.Text = LauncherLocalization.T("Battlefield V 私有服务器启动器");
        LoadingTextBlock.Text = LauncherLocalization.T("正在加载启动器...");
        VersionText.Text = LauncherVersion.Current.Display;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void StopAnimation() => LoadingAnimation.Stop();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadingAnimation.Begin();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        LoadingAnimation.Stop();
    }

    private static PathGeometry CreateSpinnerArcGeometry()
    {
        const double cx = 10.5, cy = 10.5, radius = 10.5;
        const double startAngle = -90d;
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
        return geometry;
    }
}
