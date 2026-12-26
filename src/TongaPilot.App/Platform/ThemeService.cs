using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Application.Launcher;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace TongaPilot.Platform;

/// <summary>
/// Keeps the original Tonga-Pilot dark HUD appearance in the WinUI shell:
/// a fixed dark theme over the embedded BFV artwork/HUD overlay. Theme
/// selection, Mica and light/system Fluent skins are intentionally not used.
/// </summary>
internal sealed class ThemeService : IDisposable
{
    private readonly Window _window;
    private readonly FrameworkElement _root;
    private readonly Border _solidFallback;
    private AccessibilitySettings? _accessibility;
    private bool _disposed;
    private bool _highContrast;

    public ThemeService(Window window, LauncherContext context, FrameworkElement root, Border solidFallback)
    {
        _window = window;
        _root = root;
        _solidFallback = solidFallback;
        _root.ActualThemeChanged += OnActualThemeChanged;
        try
        {
            _accessibility = new AccessibilitySettings();
            _highContrast = _accessibility.HighContrast;
            _accessibility.HighContrastChanged += OnHighContrastChanged;
        }
        catch
        {
            _accessibility = null;
        }
    }

    public string BackdropMode { get; private set; } = "HudBackdrop";
    public bool MicaSupported => false;

    public void Apply()
    {
        if (_disposed)
            return;
        _root.RequestedTheme = ElementTheme.Dark;
        UpdateBackdropAndTitleBar();
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args) => UpdateBackdropAndTitleBar();

    private void OnHighContrastChanged(AccessibilitySettings sender, object args)
    {
        _root.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                _highContrast = sender.HighContrast;
                UpdateBackdropAndTitleBar();
            }
            catch
            {
                // Ignore a late system notification during shutdown.
            }
        });
    }

    private void UpdateBackdropAndTitleBar()
    {
        if (_disposed)
            return;
        _window.SystemBackdrop = null;
        _solidFallback.Visibility = Visibility.Visible;
        BackdropMode = _highContrast ? "HudBackdropHighContrast" : "HudBackdrop";
        ApplyTitleBarColors();
    }

    private void ApplyTitleBarColors()
    {
        try
        {
            var titleBar = _window.AppWindow.TitleBar;
            if (titleBar is null)
                return;
            if (_highContrast)
            {
                titleBar.ButtonBackgroundColor = null;
                titleBar.ButtonInactiveBackgroundColor = null;
                titleBar.ButtonForegroundColor = null;
                titleBar.ButtonInactiveForegroundColor = null;
                titleBar.ButtonHoverBackgroundColor = null;
                titleBar.ButtonHoverForegroundColor = null;
                titleBar.ButtonPressedBackgroundColor = null;
                titleBar.ButtonPressedForegroundColor = null;
                return;
            }
            var foreground = Color.FromArgb(255, 232, 250, 255);
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 126, 170, 188);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(64, 0, 161, 185);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(90, 0, 90, 110);
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedForegroundColor = foreground;
        }
        catch
        {
            // Title bar colors are cosmetic; caption buttons remain usable.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _root.ActualThemeChanged -= OnActualThemeChanged;
        if (_accessibility is not null)
        {
            try { _accessibility.HighContrastChanged -= OnHighContrastChanged; } catch { }
        }
    }
}
