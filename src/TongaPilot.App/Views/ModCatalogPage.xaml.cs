using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using TongaPilot.ViewModels;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace TongaPilot.Views;

public sealed partial class ModCatalogPage : UserControl
{
    private const double FlightDurationMs = 260;
    private readonly HashSet<Storyboard> _flightStoryboards = new();
    private Storyboard? _badgePopStoryboard;
    private Storyboard? _queueHitStoryboard;
    private bool _isLoaded;
    private bool _badgePopActive;
    private Button? _lastPointerDownloadSource;

    public ModCatalogPage(ModCatalogViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PageChanged += OnCatalogPageChanged;
        ViewModel.DownloadEnqueued += OnDownloadEnqueued;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public ModCatalogViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e) => _isLoaded = true;

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        StopFlightAnimations();
    }

    private void CategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
            ViewModel.SelectCategory(key);
    }

    private void SelectAllVisible_Click(object sender, RoutedEventArgs e) =>
        ViewModel.ToggleSelectAllVisible();

    private void CatalogSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box)
            ViewModel.Query = box.Text;
    }

    private void CatalogCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ModCatalogItemViewModel item })
            ViewModel.SelectItem(item);
    }

    private void OnCatalogPageChanged(object? sender, EventArgs e)
    {
        if (CatalogListScroll is not null)
            CatalogListScroll.ChangeView(null, 0, null, true);
    }

    private async void OpenSource_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.OpenSourceAsync();

    private void CloseQueuePopup_Click(object sender, RoutedEventArgs e) =>
        ViewModel.CloseQueuePopup();

    private void CatalogWorkspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1050;
        CategoryRailColumn.Width = new GridLength(compact ? 0 : 184);
        CategoryRailCard.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DownloadButton_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _lastPointerDownloadSource = sender as Button;
    }

    private void OnDownloadEnqueued(object? sender, ModCatalogDownloadEnqueuedEventArgs e)
    {
        if (!_isLoaded || DownloadFlightLayer is null)
            return;

        try
        {
            if (!AnimationsEnabled())
                return;

            var source = e.IsBatch
                ? DownloadSelectedButton
                : _lastPointerDownloadSource is { } pressed &&
                  pressed.Tag is string pressedKey &&
                  string.Equals(pressedKey, e.Key, StringComparison.Ordinal)
                    ? pressed
                    : FindButtonByTag(ModCatalogPageRoot, e.Key);
            _lastPointerDownloadSource = null;
            if (source is null || source.ActualWidth <= 0 || source.ActualHeight <= 0 ||
                OpenQueueButton is null || OpenQueueButton.ActualWidth <= 0 || OpenQueueButton.ActualHeight <= 0)
            {
                PopQueueBadge();
                return;
            }

            var start = source.TransformToVisual(DownloadFlightLayer)
                .TransformPoint(new Point(source.ActualWidth / 2, source.ActualHeight / 2));
            var end = OpenQueueButton.TransformToVisual(DownloadFlightLayer)
                .TransformPoint(new Point(OpenQueueButton.ActualWidth / 2, OpenQueueButton.ActualHeight / 2));
            if (!IsFinite(start) || !IsFinite(end))
            {
                PopQueueBadge();
                return;
            }

            StartFlightChip(start, end, e.ChipLabel);
        }
        catch
        {
            // Visual feedback must never break command execution or download state.
            StopFlightAnimations();
        }
    }

    private static bool AnimationsEnabled()
    {
        try
        {
            return new UISettings().AnimationsEnabled;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsFinite(Point point) =>
        !double.IsNaN(point.X) && !double.IsNaN(point.Y) &&
        !double.IsInfinity(point.X) && !double.IsInfinity(point.Y);

    private static Button? FindButtonByTag(DependencyObject root, string? key)
    {
        if (string.IsNullOrEmpty(key))
            return null;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Button button &&
                button.Tag is string tag &&
                string.Equals(tag, key, StringComparison.Ordinal) &&
                button.Visibility == Visibility.Visible &&
                button.ActualWidth > 0 && button.ActualHeight > 0)
            {
                return button;
            }

            var nested = FindButtonByTag(child, key);
            if (nested is not null)
                return nested;
        }

        return null;
    }

    private void StartFlightChip(Point start, Point end, string label)
    {
        const double chipWidth = 62;
        const double chipHeight = 36;
        var deltaX = end.X - start.X;
        var deltaY = end.Y - start.Y;
        var distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        if (distance < 16)
        {
            PopQueueBadge();
            return;
        }

        var arch = Math.Clamp(distance * 0.20, 36, 140);
        var control1 = new Point(start.X + deltaX * 0.28, start.Y + deltaY * 0.34);
        var control2 = new Point(end.X - deltaX * 0.24, end.Y + arch);

        var trail2 = CreateTrailParticle(6, Color.FromArgb(90, 255, 199, 102), start);
        var trail1 = CreateTrailParticle(9, Color.FromArgb(135, 255, 199, 102), start);
        var chip = new Border
        {
            Width = chipWidth,
            Height = chipHeight,
            Background = new SolidColorBrush(Color.FromArgb(255, 38, 27, 13)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 255, 199, 102)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new CompositeTransform(),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 215, 145)),
                FontFamily = new FontFamily("Consolas"),
                FontSize = label.Length <= 3 ? 14 : 11.5,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Canvas.SetLeft(chip, start.X - chipWidth / 2);
        Canvas.SetTop(chip, start.Y - chipHeight / 2);

        DownloadFlightLayer.Children.Add(trail2);
        DownloadFlightLayer.Children.Add(trail1);
        DownloadFlightLayer.Children.Add(chip);

        var storyboard = new Storyboard();
        AddFlightAnimation(
            storyboard, trail2, start, control1, control2, end, 0.68,
            TimeSpan.FromMilliseconds(160), TimeSpan.FromMilliseconds(60),
            0.9, 0.3, 0.38, 0.0);
        AddFlightAnimation(
            storyboard, trail1, start, control1, control2, end, 0.84,
            TimeSpan.FromMilliseconds(190), TimeSpan.FromMilliseconds(30),
            0.95, 0.35, 0.55, 0.0);
        AddFlightAnimation(
            storyboard, chip, start, control1, control2, end, 1.0,
            TimeSpan.FromMilliseconds(FlightDurationMs), TimeSpan.Zero,
            1.0, 0.45, null, null);

        storyboard.Completed += (_, _) =>
        {
            _flightStoryboards.Remove(storyboard);
            DownloadFlightLayer.Children.Remove(trail2);
            DownloadFlightLayer.Children.Remove(trail1);
            DownloadFlightLayer.Children.Remove(chip);
            if (_isLoaded)
            {
                HighlightQueueButton();
                PopQueueBadge();
            }
        };
        _flightStoryboards.Add(storyboard);
        storyboard.Begin();
    }

    private static Ellipse CreateTrailParticle(double size, Color color, Point origin)
    {
        var particle = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = new SolidColorBrush(color),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new CompositeTransform(),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(particle, origin.X - size / 2);
        Canvas.SetTop(particle, origin.Y - size / 2);
        return particle;
    }

    private static void AddFlightAnimation(
        Storyboard storyboard,
        UIElement element,
        Point start,
        Point control1,
        Point control2,
        Point end,
        double pathEnd,
        TimeSpan duration,
        TimeSpan delay,
        double scaleFrom,
        double scaleTo,
        double? opacityFrom,
        double? opacityTo)
    {
        const int samples = 12;
        var xFrames = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(duration),
            BeginTime = delay,
            EnableDependentAnimation = true
        };
        var yFrames = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(duration),
            BeginTime = delay,
            EnableDependentAnimation = true
        };
        for (var index = 0; index <= samples; index++)
        {
            var progress = (double)index / samples;
            var point = CubicBezier(start, control1, control2, end, pathEnd * progress);
            var time = KeyTime.FromTimeSpan(TimeSpan.FromTicks((long)Math.Round(duration.Ticks * progress)));
            xFrames.KeyFrames.Add(new LinearDoubleKeyFrame
            {
                KeyTime = time,
                Value = point.X - start.X
            });
            yFrames.KeyFrames.Add(new LinearDoubleKeyFrame
            {
                KeyTime = time,
                Value = point.Y - start.Y
            });
        }

        Storyboard.SetTarget(xFrames, element);
        Storyboard.SetTargetProperty(xFrames, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)");
        Storyboard.SetTarget(yFrames, element);
        Storyboard.SetTargetProperty(yFrames, "(UIElement.RenderTransform).(CompositeTransform.TranslateY)");
        storyboard.Children.Add(xFrames);
        storyboard.Children.Add(yFrames);

        var scaleX = new DoubleAnimation
        {
            From = scaleFrom,
            To = scaleTo,
            Duration = new Duration(duration),
            BeginTime = delay,
            EnableDependentAnimation = true
        };
        var scaleY = new DoubleAnimation
        {
            From = scaleFrom,
            To = scaleTo,
            Duration = new Duration(duration),
            BeginTime = delay,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(scaleX, element);
        Storyboard.SetTargetProperty(scaleX, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)");
        Storyboard.SetTarget(scaleY, element);
        Storyboard.SetTargetProperty(scaleY, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)");
        storyboard.Children.Add(scaleX);
        storyboard.Children.Add(scaleY);

        if (opacityFrom.HasValue && opacityTo.HasValue)
        {
            var fade = new DoubleAnimation
            {
                From = opacityFrom.Value,
                To = opacityTo.Value,
                Duration = new Duration(duration),
                BeginTime = delay,
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");
            storyboard.Children.Add(fade);
        }
    }

    private static Point CubicBezier(
        Point start,
        Point control1,
        Point control2,
        Point end,
        double t)
    {
        var u = 1 - t;
        var uu = u * u;
        var uuu = uu * u;
        var tt = t * t;
        var ttt = tt * t;
        return new Point(
            uuu * start.X + 3 * uu * t * control1.X + 3 * u * tt * control2.X + ttt * end.X,
            uuu * start.Y + 3 * uu * t * control1.Y + 3 * u * tt * control2.Y + ttt * end.Y);
    }

    private void PopQueueBadge()
    {
        if (_badgePopActive || !_isLoaded || QueueBadge.Visibility != Visibility.Visible)
            return;

        _badgePopActive = true;
        var storyboard = new Storyboard();
        var duration = new Duration(TimeSpan.FromMilliseconds(80));
        var scaleX = new DoubleAnimation
        {
            From = 1,
            To = 1.18,
            Duration = duration,
            AutoReverse = true,
            EnableDependentAnimation = true
        };
        var scaleY = new DoubleAnimation
        {
            From = 1,
            To = 1.18,
            Duration = duration,
            AutoReverse = true,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(scaleX, QueueBadge);
        Storyboard.SetTargetProperty(scaleX, "(UIElement.RenderTransform).(ScaleTransform.ScaleX)");
        Storyboard.SetTarget(scaleY, QueueBadge);
        Storyboard.SetTargetProperty(scaleY, "(UIElement.RenderTransform).(ScaleTransform.ScaleY)");
        storyboard.Children.Add(scaleX);
        storyboard.Children.Add(scaleY);
        storyboard.Completed += (_, _) =>
        {
            _badgePopActive = false;
            _badgePopStoryboard = null;
            if (QueueBadge.RenderTransform is ScaleTransform scale)
            {
                scale.ScaleX = 1;
                scale.ScaleY = 1;
            }
        };
        _badgePopStoryboard = storyboard;
        storyboard.Begin();
    }

    private void HighlightQueueButton()
    {
        if (!_isLoaded)
            return;
        _queueHitStoryboard?.Stop();
        QueueHitRing.Visibility = Visibility.Visible;
        if (QueueHitRing.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }

        var storyboard = new Storyboard();
        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var opacity = new DoubleAnimation
        {
            From = 0.95,
            To = 0,
            Duration = duration,
            EnableDependentAnimation = true
        };
        var scaleX = new DoubleAnimation
        {
            From = 1,
            To = 1.06,
            Duration = duration,
            EnableDependentAnimation = true
        };
        var scaleY = new DoubleAnimation
        {
            From = 1,
            To = 1.06,
            Duration = duration,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(opacity, QueueHitRing);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        Storyboard.SetTarget(scaleX, QueueHitRing);
        Storyboard.SetTargetProperty(scaleX, "(UIElement.RenderTransform).(ScaleTransform.ScaleX)");
        Storyboard.SetTarget(scaleY, QueueHitRing);
        Storyboard.SetTargetProperty(scaleY, "(UIElement.RenderTransform).(ScaleTransform.ScaleY)");
        storyboard.Children.Add(opacity);
        storyboard.Children.Add(scaleX);
        storyboard.Children.Add(scaleY);
        storyboard.Completed += (_, _) =>
        {
            QueueHitRing.Visibility = Visibility.Collapsed;
            _queueHitStoryboard = null;
        };
        _queueHitStoryboard = storyboard;
        storyboard.Begin();
    }

    private void StopFlightAnimations()
    {
        foreach (var storyboard in _flightStoryboards.ToArray())
            storyboard.Stop();
        _flightStoryboards.Clear();
        if (_badgePopStoryboard is not null)
        {
            _badgePopStoryboard.Stop();
            _badgePopStoryboard = null;
        }
        if (_queueHitStoryboard is not null)
        {
            _queueHitStoryboard.Stop();
            _queueHitStoryboard = null;
        }
        _badgePopActive = false;
        if (DownloadFlightLayer is not null)
            DownloadFlightLayer.Children.Clear();
        if (QueueHitRing is not null)
            QueueHitRing.Visibility = Visibility.Collapsed;
        if (QueueBadge.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
    }
}
