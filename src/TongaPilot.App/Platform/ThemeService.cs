using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace TongaPilot.Platform;

/// <summary>
/// Applies the stored theme preference and selects a supported system
/// backdrop. Mica is used only when the SDK reports support, transparency is
/// enabled and high contrast is off; every other case gets an opaque solid
/// theme background. No undocumented APIs or desktop sampling are used.
/// </summary>
internal sealed class ThemeService : IDisposable
{
    private readonly Window _window;
    private readonly LauncherContext _context;
    private readonly FrameworkElement _root;
    private readonly Border _solidFallback;
    private AccessibilitySettings? _accessibility;
    private bool _disposed;
    private bool _highContrast;
    private bool _transparencyEnabled = true;

    public ThemeService(Window window, LauncherContext context, FrameworkElement root, Border solidFallback)
    {
        _window = window;
        _context = context;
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

    public string BackdropMode { get; private set; } = "Solid";
    public bool MicaSupported { get; private set; }

    public void Apply()
    {
        if (_disposed)
            return;
        _root.RequestedTheme = _context.Settings.Theme switch
        {
            LauncherSettings.LightTheme => ElementTheme.Light,
            LauncherSettings.DarkTheme => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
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

    private bool ReadTransparencyEnabled()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1);
            return value is not int flag || flag != 0;
        }
        catch
        {
            return true;
        }
    }

    private void UpdateBackdropAndTitleBar()
    {
        if (_disposed)
            return;
        _transparencyEnabled = ReadTransparencyEnabled();
        MicaSupported = MicaController.IsSupported();
        var useMica = MicaSupported && !_highContrast && _transparencyEnabled;
        if (useMica)
        {
            if (_window.SystemBackdrop is not MicaBackdrop)
                _window.SystemBackdrop = new MicaBackdrop();
            _solidFallback.Visibility = Visibility.Collapsed;
            BackdropMode = "Mica";
        }
        else
        {
            _window.SystemBackdrop = null;
            _solidFallback.Visibility = Visibility.Visible;
            BackdropMode = _highContrast ? "HighContrastSolid" : "Solid";
        }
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
            var dark = _root.ActualTheme == ElementTheme.Dark ||
                       (_root.RequestedTheme == ElementTheme.Default &&
                        Microsoft.UI.Xaml.Application.Current.RequestedTheme == ApplicationTheme.Dark);
            var foreground = dark ? Colors.White : Colors.Black;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 128, 128, 128);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(22, foreground.R, foreground.G, foreground.B);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(38, foreground.R, foreground.G, foreground.B);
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
