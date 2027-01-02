using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;
using TongaPilot.ViewModels;
using TongaPilot.Views;
using Windows.Graphics;
using WinRT.Interop;

namespace TongaPilot;

public sealed partial class MainWindow : Window
{
    private const uint WmGetMinMaxInfo = 0x0024;
    private const int DwmwaCloak = 13;
    private static readonly TimeSpan StartupCloakWatchdogDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan SmokeConditionTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan SmokeFirstFrameTimeout = TimeSpan.FromSeconds(20);
    private const int SmokeConditionPollMilliseconds = 16;
    private const double MinimumLogicalWidth = 1040;
    private const double MinimumLogicalHeight = 680;
    private readonly LauncherContext _context;
    private readonly AppLaunchState _launch;
    private readonly AppWindow _appWindow;
    private readonly OverlappedPresenter? _presenter;
    private readonly ThemeService _themeService;
    private readonly Dictionary<string, FrameworkElement> _views = new(StringComparer.Ordinal);
    private readonly SubclassProc _subclassProc;
    private readonly TaskCompletionSource<bool> _firstFramePresented =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _subclassed;
    private bool _loaded;
    private bool _trackingFirstFrame;
    private int _renderedFrames;
    private bool _startupCloakActive;
    private bool _startupCloakReleaseFailureLogged;
    private bool _closeApproved;
    private bool _closeInProgress;
    private bool _smokeCompleted;
    private int _subclassId;

    internal MainWindow(LauncherContext context, AppLaunchState launch)
    {
        _context = context;
        _launch = launch;
        ViewModel = new ShellViewModel(context, launch);
        InitializeComponent();

        _appWindow = AppWindow;
        _presenter = _appWindow.Presenter as OverlappedPresenter;
        _themeService = new ThemeService(this, _context, Root, SolidFallbackBackground);
        _subclassProc = WindowSubclassProc;

        ConfigureWindow();
        ApplyLanguageToChrome();

        ViewModel.PageChanged += OnPageChanged;
        ViewModel.NavigationStateChanged += OnNavigationStateChanged;
        ViewModel.ThemeChangeRequested += OnThemeChangeRequested;
        _context.Localization.LanguageChanged += OnLanguageChanged;
        _context.RequestAppClose = OnRequestAppClose;
        if (_launch.SingleInstance is not null)
            _launch.SingleInstance.ArgumentsReceived += OnForwardedArguments;
        Root.Loaded += OnRootLoaded;
        Root.SizeChanged += OnRootSizeChanged;
        _appWindow.Closing += OnAppWindowClosing;
        Closed += OnWindowClosed;

        // Build the initial HUD view before Activate so the first composition
        // already contains the real start page. Keep the loading window on top
        // until the first rendered frames are observed (see App.OnLaunched).
        _themeService.Apply();
        ShowCurrentPage();
        InitialViewPreparedBeforeActivation = PageHost.Children.Count > 0;
    }

    public ShellViewModel ViewModel { get; }
    internal bool InitialViewPreparedBeforeActivation { get; }
    internal bool StartupCloakApplied { get; private set; }
    internal bool StartupCloakReleased { get; private set; }

    internal async Task<bool> WaitForFirstPresentedFrameAsync(TimeSpan timeout)
    {
        if (_firstFramePresented.Task.IsCompleted)
            return await _firstFramePresented.Task.ConfigureAwait(true);
        var completed = await Task.WhenAny(_firstFramePresented.Task, Task.Delay(timeout)).ConfigureAwait(true);
        if (completed == _firstFramePresented.Task)
            return await _firstFramePresented.Task.ConfigureAwait(true);
        ReleaseStartupCloak();
        return false;
    }

    private void TrackFirstPresentedFrame()
    {
        if (_trackingFirstFrame)
            return;
        _trackingFirstFrame = true;
        CompositionTarget.Rendering += OnCompositionTargetRendering;
        if (_startupCloakActive)
            _ = ReleaseStartupCloakAfterWatchdogAsync();
    }

    private void OnCompositionTargetRendering(object? sender, object e)
    {
        // Rendering fires while a frame is being prepared. Waiting for two
        // callbacks gives the compositor a complete frame after Root.Loaded.
        if (++_renderedFrames < 2)
            return;
        if (!ReleaseStartupCloak())
            return;
        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _launch.MainWindowFirstFramePresented = true;
        _firstFramePresented.TrySetResult(true);
    }

    private void ApplyStartupCloak()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd == 0)
        {
            _context.Log.Warn("Could not apply the main window startup cloak: the window handle is unavailable.");
            return;
        }
        try
        {
            var cloaked = 1;
            var result = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloaked, sizeof(int));
            if (result == 0)
            {
                _startupCloakActive = true;
                StartupCloakApplied = true;
            }
            else
            {
                _context.Log.Warn($"Could not apply the main window startup cloak (HRESULT 0x{result:X8}).");
            }
        }
        catch (Exception ex)
        {
            try { _context.Log.Warn("Could not apply the main window startup cloak: " + ex.Message); } catch { }
        }
    }

    internal bool ReleaseStartupCloak()
    {
        if (!_startupCloakActive)
            return true;
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var uncloaked = 0;
            var result = hwnd == 0
                ? -1
                : DwmSetWindowAttribute(hwnd, DwmwaCloak, ref uncloaked, sizeof(int));
            if (result == 0)
            {
                _startupCloakActive = false;
                StartupCloakReleased = true;
                return true;
            }
            if (!_startupCloakReleaseFailureLogged)
            {
                _startupCloakReleaseFailureLogged = true;
                try
                {
                    _context.Log.Warn(
                        $"Could not release the main window startup cloak (HRESULT 0x{result:X8}).");
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            if (!_startupCloakReleaseFailureLogged)
            {
                _startupCloakReleaseFailureLogged = true;
                try { _context.Log.Warn("Could not release the main window startup cloak: " + ex.Message); } catch { }
            }
        }
        return false;
    }

    private async Task ReleaseStartupCloakAfterWatchdogAsync()
    {
        await Task.Delay(StartupCloakWatchdogDelay).ConfigureAwait(true);
        if (!_startupCloakActive)
            return;
        if (ReleaseStartupCloak())
        {
            try
            {
                _context.Log.Warn(
                    "The startup cloak watchdog released the main window before the first rendered frame signal completed.");
            }
            catch { }
        }
    }

    private static string T(string source) => LauncherLocalization.T(source);

    private void ConfigureWindow()
    {
        Title = ViewModel.WindowTitle;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "launcher-icon.ico");
            if (File.Exists(iconPath))
                _appWindow.SetIcon(iconPath);
        }
        catch
        {
            // The window icon is cosmetic; continue without it.
        }

        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(DragRegion);
        }
        catch
        {
            // Fall back to a standard platform title bar when custom title bar
            // APIs are unavailable on the current system build.
            ExtendsContentIntoTitleBar = false;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd != 0)
        {
            _subclassId = 101;
            _subclassed = SetWindowSubclass(hwnd, _subclassProc, (nuint)_subclassId, 0);
        }

        try
        {
            var dpi = hwnd != 0 ? GetDpiForWindow(hwnd) : 96;
            var scale = Math.Max(1.0, dpi / 96.0);
            var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
            var work = display.WorkArea;
            var width = Math.Min((int)Math.Round(1280 * scale), Math.Max(860, work.Width - 64));
            var height = Math.Min((int)Math.Round(820 * scale), Math.Max(600, work.Height - 64));
            var x = work.X + Math.Max(0, (work.Width - width) / 2);
            var y = work.Y + Math.Max(0, (work.Height - height) / 2);
            _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
        }
        catch
        {
            _appWindow.Resize(new SizeInt32(1280, 820));
        }

        // Keep the still-hidden native window out of DWM until its first XAML
        // frame is ready. Calling Activate alone makes its black client area
        // visible before WinUI renders any content.
        ApplyStartupCloak();
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
            return;
        _loaded = true;
        TrackFirstPresentedFrame();
        UpdateTitleBarInset();
        ViewModel.NotifyExternalNavigationStateChanged();
        ShowCurrentPage();
        try
        {
            await ViewModel.InitializeAsync().ConfigureAwait(true);
            if (_launch.IsSmokeTest)
                await RunSmokeTestAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Error("Window initialization failed: " + ex.Message);
            if (_launch.IsSmokeTest)
            {
                Environment.ExitCode = 1;
                CloseFromSmoke();
            }
            else
            {
                await _context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("启动器遇到错误，请重启后重试。"),
                    UserMessageKind.Error);
            }
        }
    }

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleBarInset();

    private void UpdateTitleBarInset()
    {
        try
        {
            var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
            var inset = _appWindow.TitleBar.RightInset;
            AppTitleBar.Padding = new Thickness(14, 0, Math.Max(14, inset / scale + 8), 0);
        }
        catch
        {
            // Keep the design-time padding when the title bar is unavailable.
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Title = ViewModel.WindowTitle;
        ApplyLanguageToChrome();
    }

    private void ApplyLanguageToChrome()
    {
        CmdBack.Label = T("返回");
        CmdReturnMain.Label = T("主菜单");
        CmdCloseRoom.Label = T("关闭房间");
        CmdReturnRoomConsole.Label = T("房间控制台");
        CmdReturnStart.Label = T("启动页");
        HelpStatusButton.Content = T("帮助");
        LanguageStatusLabel.Text = T("语言");
    }

    private void OnPageChanged(object? sender, EventArgs e) => ShowCurrentPage();

    private void OnNavigationStateChanged(object? sender, EventArgs e) => SyncNavigationState();

    private void ShowCurrentPage()
    {
        var page = ViewModel.CurrentPage;
        if (page is null)
            return;
        if (!_views.TryGetValue(page.PageId, out var view))
        {
            view = CreateView(page);
            _views[page.PageId] = view;
            PageHost.Children.Add(view);
        }
        foreach (var child in PageHost.Children.OfType<FrameworkElement>())
            child.Visibility = ReferenceEquals(child, view) ? Visibility.Visible : Visibility.Collapsed;
        SyncNavigationState();
    }

    private static FrameworkElement CreateView(IPageViewModel page) => page switch
    {
        StartPageViewModel start => new StartPage(start),
        SettingsViewModel settings => new SettingsPage(settings),
        HelpViewModel help => new HelpPage(help),
        MainMenuViewModel menu => new MainMenuPage(menu),
        OnlineHostViewModel onlineHost => new OnlineHostPage(onlineHost),
        OnlineRoomViewModel onlineRoom => new OnlineRoomPage(onlineRoom),
        OnlineServersViewModel onlineServers => new OnlineServersPage(onlineServers),
        OnlineRoomDetailViewModel onlineDetail => new OnlineRoomDetailPage(onlineDetail),
        LanHostViewModel lanHost => new LanHostPage(lanHost),
        LanRoomViewModel lanRoom => new LanRoomPage(lanRoom),
        LanBrowseViewModel lanBrowse => new LanBrowsePage(lanBrowse),
        LanRoomDetailViewModel lanDetail => new LanRoomDetailPage(lanDetail),
        RotationViewModel rotation => new RotationPage(rotation),
        ServerSettingsViewModel serverSettings => new ServerSettingsPage(serverSettings),
        BotBehaviorViewModel botBehavior => new BotBehaviorPage(botBehavior),
        ConsoleViewModel console => new ConsolePage(console),
        ModsViewModel mods => new ModsPage(mods),
        ModCatalogViewModel catalog => new ModCatalogPage(catalog),
        AppliedModsViewModel appliedMods => new AppliedModsPage(appliedMods),
        LanModListViewModel lanModList => new LanModListPage(lanModList),
        _ => throw new InvalidOperationException("No view is registered for page '" + page.PageId + "'.")
    };

    private void SyncNavigationState()
    {
        if (!_loaded)
            return;
        CmdBack.Visibility = ViewModel.ShowBack ? Visibility.Visible : Visibility.Collapsed;
        CmdReturnMain.Visibility = ViewModel.ShowReturnToMain ? Visibility.Visible : Visibility.Collapsed;
        CmdCloseRoom.Visibility = ViewModel.ShowCloseRoom ? Visibility.Visible : Visibility.Collapsed;
        CmdReturnRoomConsole.Visibility = ViewModel.ShowReturnRoomConsole ? Visibility.Visible : Visibility.Collapsed;
        CmdReturnStart.Visibility = ViewModel.ShowReturnToStart ? Visibility.Visible : Visibility.Collapsed;
        ActionBarDivider.Visibility = CmdBack.Visibility == Visibility.Visible &&
            new[] { CmdReturnRoomConsole, CmdReturnMain, CmdReturnStart, CmdCloseRoom }
                .Any(button => button.Visibility == Visibility.Visible)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnBackClick(object sender, RoutedEventArgs e) => await ViewModel.GoBackAsync();
    private async void OnReturnMainClick(object sender, RoutedEventArgs e) => await ViewModel.ReturnToMainMenuAsync();
    private async void OnCloseRoomClick(object sender, RoutedEventArgs e) => await ViewModel.CloseHostedRoomAsync();
    private async void OnReturnRoomConsoleClick(object sender, RoutedEventArgs e) => await ViewModel.ReturnToRoomConsoleAsync();
    private async void OnReturnStartClick(object sender, RoutedEventArgs e) => await ViewModel.ReturnToStartAsync();
    private async void OnHelpStatusClick(object sender, RoutedEventArgs e) => await ViewModel.NavigateAsync(PageIds.Help);

    private void OnThemeChangeRequested(object? sender, EventArgs e) => _themeService.Apply();

    private void OnForwardedArguments(string[] arguments)
    {
        _context.Dispatcher.Post(async () =>
        {
            try
            {
                if (_presenter?.State == OverlappedPresenterState.Minimized)
                    _presenter.Restore();
                Activate();
                await ViewModel.HandleForwardedArgumentsAsync(arguments);
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Forwarded argument handling failed: " + ex.Message);
            }
        });
    }

    private void OnRequestAppClose() => _ = CloseForApplicationRequestAsync();

    private async Task CloseForApplicationRequestAsync()
    {
        if (_closeInProgress)
            return;
        _closeInProgress = true;
        try
        {
            await FinalizeAndCloseAsync();
        }
        catch (Exception ex)
        {
            _context.Log.Error("Closing for an application request failed: " + ex.Message);
            _closeInProgress = false;
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeApproved)
            return;
        args.Cancel = true;
        if (_closeInProgress)
            return;
        _closeInProgress = true;
        try
        {
            if (_launch.IsSmokeTest)
            {
                _closeApproved = true;
                Close();
                return;
            }
            if (!_context.IsUpdateApplying)
            {
                if (!await ConfirmCloseAsync())
                {
                    _closeInProgress = false;
                    return;
                }
            }
            await FinalizeAndCloseAsync();
        }
        catch (Exception ex)
        {
            _context.Log.Error("Window close failed: " + ex.Message);
            _closeInProgress = false;
        }
    }

    private async Task<bool> ConfirmCloseAsync()
    {
        var featurePages = ViewModel.Pages.Where(page => page.IsFeaturePage).ToList();
        var trackedRunning = _context.Runtime.HasTrackedGame && _context.Runtime.IsTrackedGameRunning;
        if (trackedRunning)
        {
            var confirmed = await _context.Dialogs.ConfirmAsync(
                T("关闭游戏并退出？"),
                T("关闭启动器将同时关闭正在运行的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
                  "如果游戏没有及时响应关闭，将被强制结束。不会结束 Steam 或 EAAC 服务。\n\n" +
                  "是否关闭游戏并退出启动器？"),
                T("确认关闭"), T("取消"), dangerous: true);
            if (!confirmed)
                return false;
            foreach (var page in featurePages)
            {
                if (!await page.ConfirmCloseAsync())
                    return false;
            }
            var result = await _context.Dialogs.RunBlockingProgressAsync(
                T("正在关闭游戏…"), T("正在等待 Battlefield V 退出，请稍候。"),
                () => _context.Runtime.ShutdownTrackedGameAsync());
            if (!result.Succeeded)
            {
                await _context.Dialogs.ShowMessageAsync(T("无法关闭游戏"),
                    T("无法关闭 Battlefield V。启动器将保持打开，请手动退出游戏后重试。"), UserMessageKind.Warning);
                return false;
            }
            return true;
        }

        foreach (var page in featurePages)
        {
            if (!await page.ConfirmCloseAsync())
                return false;
        }
        return true;
    }

    private async Task FinalizeAndCloseAsync()
    {
        try { _context.Log.Info("Launcher is closing."); } catch { }
        try { _context.SaveSettings(); } catch (Exception ex) { _context.Log.Warn("Could not save settings on exit: " + ex.Message); }
        try { _context.ClearSessions(); } catch (Exception ex) { _context.Log.Warn("Could not clear sessions on exit: " + ex.Message); }
        try { await _context.Runtime.DisposeAsync(); } catch (Exception ex) { _context.Log.Warn("Runtime cleanup failed on exit: " + ex.Message); }
        try { _context.LifetimeSource.Cancel(); } catch { }
        _closeApproved = true;
        Close();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        try
        {
            if (_subclassed)
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                RemoveWindowSubclass(hwnd, _subclassProc, (nuint)_subclassId);
                _subclassed = false;
            }
        }
        catch { }
        if (_launch.SingleInstance is not null)
            _launch.SingleInstance.ArgumentsReceived -= OnForwardedArguments;
        _context.Localization.LanguageChanged -= OnLanguageChanged;
        _context.RequestAppClose = null;
        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _startupCloakActive = false;
        _firstFramePresented.TrySetResult(false);
        try { _themeService.Dispose(); } catch { }
        try { ViewModel.Dispose(); } catch { }
        _views.Clear();
    }

    private void CloseFromSmoke()
    {
        if (_smokeCompleted)
            return;
        _smokeCompleted = true;
        _closeApproved = true;
        Close();
    }

    private async Task RunSmokeTestAsync()
    {
        var smokeWatch = Stopwatch.StartNew();
        var phaseWatch = Stopwatch.StartNew();
        var timings = new List<string>();
        void MarkPhase(string name)
        {
            timings.Add($"{name}={phaseWatch.ElapsedMilliseconds}ms");
            phaseWatch.Restart();
        }

        try
        {
            if (_launch.SmokeInvalidProfile is not null)
                throw new InvalidOperationException(
                    $"Unknown UI smoke profile '{_launch.SmokeInvalidProfile}'. Use core or full.");
            var detailGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in _launch.SmokeDetailGroups)
            {
                if (!SmokeOptions.AllDetailGroups.Contains(group, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Unknown UI smoke detail group '{group}'. Use {string.Join(", ", SmokeOptions.AllDetailGroups)} or --ui-smoke-profile=full.");
                detailGroups.Add(group);
            }
            var fullProfile = _launch.SmokeProfile == SmokeProfile.Full;
            bool WantsDetail(string group) => fullProfile || detailGroups.Contains(group);

            if (!InitialViewPreparedBeforeActivation)
                throw new InvalidOperationException("The initial HUD view was not prepared before the main window was activated.");
            var firstFramePresented = await WaitForFirstPresentedFrameAsync(SmokeFirstFrameTimeout).ConfigureAwait(true);
            if (!firstFramePresented || !_launch.MainWindowFirstFramePresented)
                throw new InvalidOperationException(
                    $"The main window first-frame presentation signal did not complete within {SmokeFirstFrameTimeout.TotalSeconds:0} seconds " +
                    $"(renderedFrames={_renderedFrames}, cloakApplied={StartupCloakApplied}, cloakReleased={StartupCloakReleased}).");
            if (!StartupCloakApplied)
                throw new InvalidOperationException("The main window was not cloaked before activation.");
            if (!StartupCloakReleased)
                throw new InvalidOperationException("The main window remained DWM-cloaked after its first frame.");
            if (!await WaitForSmokeConditionAsync(() =>
                    Root.XamlRoot is not null && Root.ActualWidth > 0 && Root.ActualHeight > 0))
                throw new InvalidOperationException("The WinUI root did not complete layout within 2 seconds.");
            _context.Log.Info(
                $"UI smoke window: outer={_appWindow.Size.Width}x{_appWindow.Size.Height}px, " +
                $"root={Root.ActualWidth:0.##}x{Root.ActualHeight:0.##} DIP, " +
                $"scale={Math.Max(1.0, Root.XamlRoot?.RasterizationScale ?? 1.0):0.##}.");
            MarkPhase("startup");

            if (WantsDetail("styles"))
            {
                if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaCard", out var cardStyle) || cardStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPageTitle", out var titleStyle) || titleStyle is not Style)
                    throw new InvalidOperationException("The shared WinUI styles are missing.");
                if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPagePadding", out var pagePadding) ||
                    pagePadding is not Thickness inset || inset.Left < 28 || inset.Right < 28)
                    throw new InvalidOperationException("The shared page inset does not clear the HUD background frame.");
                if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPlainButton", out var plainButtonStyle) ||
                    !ReferenceEquals(HelpStatusButton.Style, plainButtonStyle))
                    throw new InvalidOperationException("The status-bar Help action must stay borderless.");
                if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaCheckBoxTemplate", out var checkTemplate) ||
                    checkTemplate is not ControlTemplate)
                    throw new InvalidOperationException("The shared HUD CheckBox template is missing.");
                if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaTopBarButton", out var topBarStyle) ||
                    topBarStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaTopBarButtonTemplate", out var topBarTemplate) ||
                    topBarTemplate is not ControlTemplate ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPageConsoleButton", out var pageConsoleStyle) ||
                    pageConsoleStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPageHeaderActionButton", out var pageHeaderActionStyle) ||
                    pageHeaderActionStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPageActionButton", out var pageActionStyle) ||
                    pageActionStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaRadioButtonTemplate", out var radioTemplate) ||
                    radioTemplate is not ControlTemplate ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaFlyoutPresenterStyle", out var flyoutStyle) ||
                    flyoutStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaRuleCategoryTab", out var ruleTabStyle) ||
                    ruleTabStyle is not Style ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaTextPrimaryBrush", out var navigationBrush) ||
                    navigationBrush is not Brush ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaReleaseNotesRuleBrush", out var notesRuleBrush) ||
                    notesRuleBrush is not SolidColorBrush ||
                    !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaReleaseNotesCodeBackgroundBrush", out var notesCodeBackground) ||
                    notesCodeBackground is not SolidColorBrush)
                    throw new InvalidOperationException("The shared HUD popup, radio or top-bar button styles are missing.");
                if (StatusFooter.Padding.Left < 28 || StatusFooter.Padding.Right < 28 ||
                    StatusFooter.Margin.Top != 0 ||
                    StatusFooter.Margin.Bottom < 6 ||
                    HelpStatusButton.FontSize != LanguageStatusLabel.FontSize ||
                    LanguageCombo is not TongaPilot.Controls.HudComboBox ||
                    LanguageCombo.ActualHeight > 28 ||
                    CmdBack.FontSize != 13 || CmdBack.Padding.Left != 11 || CmdBack.MinHeight != 32 ||
                    Grid.GetColumn(ActionBar) != 1 ||
                    !ReferenceEquals(ActionBar.Parent, AppTitleBar) ||
                    ActionBar.HorizontalAlignment != HorizontalAlignment.Right ||
                    !ReferenceEquals(CmdBack.Parent, ActionBar) || !ReferenceEquals(CmdBack.Foreground, navigationBrush) ||
                    !ReferenceEquals(CmdBack.Style, topBarStyle) ||
                    ActionBar.Children.OfType<Button>().Any(button =>
                        button is not Controls.TopBarNavButton || !ReferenceEquals(button.Style, topBarStyle)) ||
                    ActionBar.Children.OfType<Controls.TopBarNavButton>().Any(button =>
                        string.IsNullOrWhiteSpace(button.Label) || string.IsNullOrWhiteSpace(button.Glyph)) ||
                    !ActionBar.Children.OfType<Button>().Select(button => button.Name).OrderBy(name => name)
                        .SequenceEqual(new[]
                        {
                            "CmdBack", "CmdCloseRoom", "CmdReturnMain", "CmdReturnRoomConsole", "CmdReturnStart"
                        }) ||
                    ActionBarDivider.Visibility != (CmdBack.Visibility == Visibility.Visible &&
                        new[] { CmdReturnRoomConsole, CmdReturnMain, CmdReturnStart, CmdCloseRoom }
                            .Any(button => button.Visibility == Visibility.Visible)
                        ? Visibility.Visible
                        : Visibility.Collapsed))
                    throw new InvalidOperationException("The HUD status footer or grouped navigation rail is not laid out correctly.");
                if (StatusActionStack.Margin.Bottom != 0 ||
                    HelpStatusButton.FontSize != 12 || LanguageStatusLabel.FontSize != 12 || LanguageCombo.FontSize != 12 ||
                    OnlineCountLabel.FontSize != 12 || OnlineCountValue.FontSize != 12)
                    throw new InvalidOperationException(
                        "The status-bar left and right text must all use 12px and share one vertical center.");
                double StatusCenterY(FrameworkElement element) =>
                    element.TransformToVisual(StatusFooter).TransformPoint(new Windows.Foundation.Point(0, 0)).Y +
                    element.ActualHeight / 2;
                var helpCenterY = StatusCenterY(HelpStatusButton);
                if (OnlineIndicator.VerticalAlignment != VerticalAlignment.Center ||
                    OnlineCountLabel.VerticalAlignment != VerticalAlignment.Center ||
                    OnlineCountValue.VerticalAlignment != VerticalAlignment.Center ||
                    Math.Abs(StatusCenterY(OnlineIndicator) - helpCenterY) > 1.5 ||
                    Math.Abs(StatusCenterY(OnlineCountLabel) - helpCenterY) > 1.5 ||
                    Math.Abs(StatusCenterY(OnlineCountValue) - helpCenterY) > 1.5)
                    throw new InvalidOperationException(
                        "The status-bar online indicator must stay vertically centered with the help row.");
                var footerTop = StatusFooter.TransformToVisual(Root)
                    .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                var pageHostBottom = PageHost.TransformToVisual(Root)
                    .TransformPoint(new Windows.Foundation.Point(0, PageHost.ActualHeight)).Y;
                if (footerTop < pageHostBottom - 0.5)
                    throw new InvalidOperationException("The HUD status footer overlaps the PageHost viewport.");
                if (AppTitleBar.ActualHeight < 32 || DragRegion.ActualHeight <= 0)
                    throw new InvalidOperationException("The HUD command rail and its drag region are not laid out.");
            }
            MarkPhase("styles");

            var allowed = new[] { PageIds.Start, PageIds.Settings, PageIds.Help, PageIds.Mods, PageIds.ModCatalog };
            var validatedInputCount = 0;
            var requested = _launch.SmokePageIds.Count == 0
                ? allowed
                : _launch.SmokePageIds.Select(id => id.ToLowerInvariant()).ToArray();
            foreach (var id in requested)
            {
                if (!allowed.Contains(id))
                    throw new InvalidOperationException($"Unknown UI smoke page '{id}'. Use start, settings, help, mods or mod-catalog.");
            }

            // Settings and Help are available before RCON unlock. Their Back
            // action must return to the previous shell page in that state too.
            foreach (var id in new[] { PageIds.Settings, PageIds.Help, PageIds.Mods, PageIds.ModCatalog })
            {
                if (!await ViewModel.NavigateAsync(id))
                    throw new InvalidOperationException($"UI smoke test could not enter locked page '{id}'.");
                if (!ViewModel.ShowBack || CmdBack.Visibility != Visibility.Visible)
                    throw new InvalidOperationException($"UI smoke test back action is missing on '{id}'.");
                if (!ActionBar.Children.OfType<Button>().Any(button => button.Visibility == Visibility.Visible))
                    throw new InvalidOperationException($"UI smoke test navigation group is missing on '{id}'.");
                if (!await ViewModel.GoBackAsync() || ViewModel.CurrentPageId != PageIds.Start)
                    throw new InvalidOperationException($"UI smoke test back action did not return from '{id}' to Start.");
                if (CmdBack.Visibility != Visibility.Collapsed)
                    throw new InvalidOperationException("The back action must hide at the Start page.");
                if (ActionBar.Children.OfType<Button>().Any(button => button.Visibility == Visibility.Visible))
                    throw new InvalidOperationException("The navigation rail must be empty at the Start page.");
            }
            MarkPhase("locked-navigation");

            foreach (var id in requested)
            {
                if (!await ViewModel.NavigateAsync(id))
                    throw new InvalidOperationException($"UI smoke test could not select page '{id}'.");
                if (!await WaitForSmokeConditionAsync(() =>
                        ViewModel.CurrentPageId == id &&
                        PageHost.Children.OfType<FrameworkElement>().Any(element =>
                            element.Visibility == Visibility.Visible &&
                            element.ActualWidth > 0 && element.ActualHeight > 0)))
                {
                    if (ViewModel.CurrentPageId != id)
                        throw new InvalidOperationException($"UI smoke test current page mismatch for '{id}'.");
                    throw new InvalidOperationException($"UI smoke test page '{id}' is not visible within 2 seconds.");
                }
                var view = PageHost.Children.OfType<FrameworkElement>()
                    .FirstOrDefault(element => element.Visibility == Visibility.Visible);
                if (view is null)
                    throw new InvalidOperationException($"UI smoke test page '{id}' is not visible.");
                var rootName = id switch
                {
                    PageIds.Start => "StartPageRoot",
                    PageIds.Settings => "SettingsPageRoot",
                    PageIds.Mods => "ModsPageRoot",
                    PageIds.ModCatalog => "ModCatalogPageRoot",
                    _ => "HelpPageRoot"
                };
                if (view.FindName(rootName) is not Grid shellRoot)
                    throw new InvalidOperationException($"UI smoke test page '{id}' root is invalid.");
                if (id == PageIds.Mods)
                {
                    if (shellRoot.FindName("ModsColumns") is not Grid modsColumns ||
                        modsColumns.ColumnDefinitions.Count != 2 ||
                        modsColumns.ColumnDefinitions.Any(column => column.Width.GridUnitType != GridUnitType.Star) ||
                        shellRoot.FindName("CatalogCard") is not FrameworkElement catalogCard ||
                        shellRoot.FindName("ManagementCard") is not FrameworkElement managementCard ||
                        Grid.GetColumn(catalogCard) != 0 || Grid.GetColumn(managementCard) != 1 ||
                        shellRoot.FindName("ImportModsButton") is not Button importMods ||
                        !ReferenceEquals(importMods.Command, ViewModel.Mods.ImportCommand) ||
                        !Equals(importMods.Content, ViewModel.Mods.ImportLabel) ||
                        shellRoot.FindName("OpenModsFolderButton") is not Button openModsFolder ||
                        !ReferenceEquals(openModsFolder.Command, ViewModel.Mods.OpenModsFolderCommand) ||
                        shellRoot.FindName("RefreshModsButton") is not Button refreshMods ||
                        !ReferenceEquals(refreshMods.Command, ViewModel.Mods.RefreshCommand) ||
                        shellRoot.FindName("SaveChangesButton") is not Button saveMods ||
                        !ReferenceEquals(saveMods.Command, ViewModel.Mods.SaveChangesCommand) ||
                        !Equals(saveMods.Content, ViewModel.Mods.SaveChangesLabel) ||
                        shellRoot.FindName("RebuildAfterUninstallButton") is not null ||
                        shellRoot.FindName("InstallStateMessage") is not TextBlock installStateMessage ||
                        !Equals(installStateMessage.Text, ViewModel.Mods.InstallStateText) ||
                        installStateMessage.Visibility != Visibility.Collapsed ||
                        FindVisualDescendantByName<Button>(catalogCard, "InstallModsButton") is not null ||
                        FindVisualDescendantByName<Button>(managementCard, "InstallModsButton") is not null ||
                        !ReferenceEquals(FindVisualDescendantByName<Button>(managementCard, "SaveChangesButton"), saveMods) ||
                        FindVisualDescendantByName<Button>(managementCard, "RebuildAfterUninstallButton") is not null ||
                        shellRoot.FindName("OpenCatalogButton") is not Button openCatalog ||
                        !ReferenceEquals(openCatalog.Command, ViewModel.Mods.OpenCatalogCommand) ||
                        !Equals(openCatalog.Content, ViewModel.Mods.OpenCatalogLabel) ||
                        shellRoot.FindName("ManagedModsList") is not ListView managedMods ||
                        !managedMods.CanReorderItems || !managedMods.CanDragItems || !managedMods.AllowDrop ||
                        shellRoot.FindName("CatalogSearchRow") is not Grid catalogSearchRow ||
                        !ReferenceEquals(FindVisualDescendantByName<Grid>(catalogCard, "CatalogSearchRow"), catalogSearchRow) ||
                        FindVisualDescendantByName<Grid>(managementCard, "CatalogSearchRow") is not null ||
                        shellRoot.FindName("CatalogSearchBox") is not TextBox catalogSearch ||
                        !Equals(catalogSearch.PlaceholderText, ViewModel.Mods.CatalogSearchPlaceholder) ||
                        !Equals(AutomationProperties.GetName(catalogSearch), ViewModel.Mods.CatalogSearchPlaceholder) ||
                        shellRoot.FindName("CatalogItemsList") is not ItemsControl catalogItems ||
                        !ReferenceEquals(catalogItems.ItemsSource, ViewModel.Mods.VisibleCatalogItems) ||
                        shellRoot.FindName("CatalogNoSearchMatchesText") is not TextBlock catalogNoSearchMatches ||
                        !Equals(catalogNoSearchMatches.Text, ViewModel.Mods.NoCatalogSearchMatchesText) ||
                        shellRoot.FindName("QueueOrderHintText") is not TextBlock queueHint ||
                        !Equals(queueHint.Text, ViewModel.Mods.QueueOrderHint) ||
                        shellRoot.FindName("InstallCheckText") is not TextBlock installCheckText ||
                        !Equals(installCheckText.Text, ViewModel.Mods.InstallCheckText) ||
                        installCheckText.Visibility != Visibility.Collapsed)
                    {
                        throw new InvalidOperationException(
                            "The MOD Management page must keep search inside the local catalog, show the unified installation order hint and pre-install check on the right, remove the standalone install and reinstall buttons, and keep only Save Changes with draggable ordering.");
                    }
                    if (shellRoot.FindName("ModsUsageNotice") is not TextBlock modsUsageNotice ||
                        !Equals(modsUsageNotice.Text, ViewModel.Mods.UsageNotice) ||
                        !Equals(modsUsageNotice.Text, LauncherLocalization.T("使用前请先仔细阅读详情页面或来源页的模组说明，运行相关问题可在GitHub反馈，模组相关问题请联系原作者")) ||
                        modsUsageNotice.TextAlignment != Microsoft.UI.Xaml.TextAlignment.Right ||
                        Grid.GetRow(modsUsageNotice) != 1 ||
                        !ReferenceEquals(FindVisualDescendantByName<TextBlock>(managementCard, "ModsUsageNotice"), modsUsageNotice))
                    {
                        throw new InvalidOperationException(
                            "The MOD Management page must show the localized, right-aligned usage notice in the footer row of the right-hand management card.");
                    }
                    if (shellRoot.FindName("ManagementEmptyState") is not StackPanel managementEmptyState ||
                        shellRoot.FindName("ManagementEmptyGlyph") is not Viewbox managementEmptyGlyph ||
                        managementEmptyGlyph.Child is not Canvas managementEmptyGeometry ||
                        managementEmptyGeometry.Children.Count < 8 ||
                        shellRoot.FindName("ManagementEmptyLabel") is not TextBlock managementEmptyLabel ||
                        !Equals(managementEmptyLabel.Text, ViewModel.Mods.EmptyManagementText) ||
                        !Equals(managementEmptyLabel.Text, LauncherLocalization.T("暂未安装插件")) ||
                        managementEmptyState.Visibility != Visibility.Visible ||
                        saveMods.Visibility != Visibility.Visible ||
                        saveMods.IsEnabled)
                    {
                        throw new InvalidOperationException(
                            "The empty MOD management list must show the vector empty-state emblem and caption while keeping Save Changes visible and disabled.");
                    }
                    var iconHash = ModIconCache.TryStore(
                        _context.Paths.ModIconsDirectory,
                        Convert.FromBase64String(
                            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
                    if (iconHash is null ||
                        await ModIconImageCache.GetAsync(_context.Paths.ModIconsDirectory, iconHash) is null)
                    {
                        throw new InvalidOperationException(
                            "The MOD Management page icon cache must decode an embedded PNG icon.");
                    }
                    var searchBox = shellRoot.FindName("CatalogSearchBox") as TextBox ??
                        throw new InvalidOperationException("The local catalog search box is missing.");
                    searchBox.Text = "Vehicles";
                    if (!await WaitForSmokeConditionAsync(() =>
                            ViewModel.Mods.CatalogQuery == "Vehicles" && ViewModel.Mods.HasCatalogQuery))
                    {
                        throw new InvalidOperationException(
                            "The local catalog search query must update as the user types.");
                    }
                    searchBox.Text = string.Empty;
                    if (!await WaitForSmokeConditionAsync(() =>
                            ViewModel.Mods.CatalogQuery.Length == 0 && !ViewModel.Mods.HasCatalogQuery))
                    {
                        throw new InvalidOperationException(
                            "Clearing the local catalog search must restore the unfiltered view.");
                    }
                    var smokePendingPath = Path.Combine(
                        _context.Paths.ModsDirectory, "ui-smoke-pending.fbmod");
                    var smokePendingPathTwo = Path.Combine(
                        _context.Paths.ModsDirectory, "ui-smoke-pending-two.fbmod");
                    WriteSmokeFbmod(
                        smokePendingPath, "UI Smoke Pending", "Smoke Author",
                        "Gameplay", "1.0.0");
                    WriteSmokeFbmod(
                        smokePendingPathTwo, "UI Smoke Pending Two", "Smoke Author",
                        "Gameplay", "1.0.0");
                    if (_context.Mods.Import(new[] { smokePendingPath, smokePendingPathTwo }).Added != 2 ||
                        !await WaitForSmokeConditionAsync(() =>
                            ViewModel.Mods.CatalogItems.Count(item =>
                                item.Title.StartsWith("UI Smoke Pending", StringComparison.Ordinal)) == 2))
                    {
                        throw new InvalidOperationException(
                            "The MOD Management smoke fixture could not enter the local catalog.");
                    }
                    var smokePending = ViewModel.Mods.CatalogItems.Single(item =>
                        string.Equals(item.Title, "UI Smoke Pending", StringComparison.Ordinal));
                    var smokePendingTwo = ViewModel.Mods.CatalogItems.Single(item =>
                        string.Equals(item.Title, "UI Smoke Pending Two", StringComparison.Ordinal));
                    smokePending.IsSelected = true;
                    smokePendingTwo.IsSelected = true;
                    if (!await WaitForSmokeConditionAsync(() =>
                            ViewModel.Mods.ManagedItems.Count == 2 &&
                            ViewModel.Mods.ManagedItems.All(item =>
                                Equals(item.StateText, LauncherLocalization.T("等待安装"))) &&
                            ViewModel.Mods.SaveChangesCommand.CanExecute(null) &&
                            saveMods.IsEnabled &&
                            managementEmptyState.Visibility != Visibility.Visible &&
                            !ViewModel.Mods.RequiresLeavePrompt &&
                            Equals(ViewModel.Mods.InstallStateText,
                                LauncherLocalization.F("有 {0} 项改动，确认后点击“保存修改”。", 2)) &&
                            ViewModel.Mods.InstallCheckSeverity == RuntimeStatusSeverity.Warning))
                    {
                        throw new InvalidOperationException(
                            "Checking local MODs must append waiting entries to the unified right-hand list and enable Save Changes without blocking metadata-free plugins.");
                    }
                    if (ViewModel.Mods.ManagedItems[0].Title != "UI Smoke Pending" ||
                        ViewModel.Mods.ManagedItems[1].Title != "UI Smoke Pending Two" ||
                        !ViewModel.Mods.HasInstallCheckText ||
                        string.IsNullOrWhiteSpace(ViewModel.Mods.InstallCheckText) ||
                        !Equals(ViewModel.Mods.ManagedItems[0].UninstallLabel,
                            LauncherLocalization.T("移除")))
                    {
                        throw new InvalidOperationException(
                            "Pending entries must append in selection order with the waiting state and queue removal action.");
                    }
                    if (smokePending.CanShowDetails || smokePendingTwo.CanShowDetails ||
                        smokePending.ShowDetailsCommand.CanExecute(null) ||
                        smokePendingTwo.ShowDetailsCommand.CanExecute(null))
                    {
                        throw new InvalidOperationException(
                            "Manually imported MODs must keep the Details command disabled.");
                    }
                    if (!await WaitForSmokeConditionAsync(() =>
                            FindVisualDescendantByName<Button>(catalogItems, "CatalogDetailsButton") is
                                { IsEnabled: false, Visibility: Visibility.Visible } catalogDetails &&
                            Equals(catalogDetails.Content, LauncherLocalization.T("详情")) &&
                            FindVisualDescendantByName<Button>(managedMods, "ManagedDetailsButton") is
                                { IsEnabled: false, Visibility: Visibility.Visible } managedDetails &&
                            Equals(managedDetails.Content, LauncherLocalization.T("详情"))))
                    {
                        throw new InvalidOperationException(
                            "Manually imported MODs must show disabled Details buttons in both lists.");
                    }
                    if (FindVisualDescendantByName<Button>(catalogItems, "CatalogDetailsButton") is not { } catalogDetailsButton ||
                        FindVisualDescendantByName<Button>(catalogItems, "CatalogDeleteButton") is not { } catalogDeleteButton ||
                        VisualTreeHelper.GetParent(catalogDetailsButton) is not StackPanel catalogActionPanel ||
                        !ReferenceEquals(VisualTreeHelper.GetParent(catalogDeleteButton), catalogActionPanel) ||
                        FindVisualDescendantByName<Button>(managedMods, "ManagedDetailsButton") is not { } managedDetailsButton ||
                        FindVisualDescendantByName<Button>(managedMods, "ManagedUninstallButton") is not { } managedUninstallButton ||
                        VisualTreeHelper.GetParent(managedDetailsButton) is not StackPanel managedActionPanel ||
                        !ReferenceEquals(VisualTreeHelper.GetParent(managedUninstallButton), managedActionPanel))
                    {
                        throw new InvalidOperationException(
                            "MOD Details buttons must share the action column with the red Delete / Uninstall buttons.");
                    }
                    var catalogActionChildren = catalogActionPanel.Children.OfType<FrameworkElement>().ToList();
                    var managedActionChildren = managedActionPanel.Children.OfType<FrameworkElement>().ToList();
                    if (catalogActionChildren.IndexOf(catalogDetailsButton) >= catalogActionChildren.IndexOf(catalogDeleteButton) ||
                        managedActionChildren.IndexOf(managedDetailsButton) >= managedActionChildren.IndexOf(managedUninstallButton))
                    {
                        throw new InvalidOperationException(
                            "MOD Details buttons must be placed above the red Delete / Uninstall buttons.");
                    }
                    var managedItemsBeforeMove = ViewModel.Mods.ManagedItems.ToArray();
                    var managedMoveActions = new List<NotifyCollectionChangedAction>();
                    void TrackManagedMove(object? sender, NotifyCollectionChangedEventArgs args) =>
                        managedMoveActions.Add(args.Action);
                    ViewModel.Mods.ManagedItems.CollectionChanged += TrackManagedMove;
                    try
                    {
                        ViewModel.Mods.ManagedItems[1].MoveUpCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                                ViewModel.Mods.ManagedItems.Count == 2 &&
                                ViewModel.Mods.ManagedItems[0].Title == "UI Smoke Pending Two" &&
                                ViewModel.Mods.ManagedItems[1].Title == "UI Smoke Pending"))
                        {
                            throw new InvalidOperationException(
                                "Reordering the unified right-hand list must move a pending entry to another position.");
                        }
                    }
                    finally
                    {
                        ViewModel.Mods.ManagedItems.CollectionChanged -= TrackManagedMove;
                    }
                    if (managedMoveActions.Count != 1 ||
                        managedMoveActions[0] != NotifyCollectionChangedAction.Move ||
                        !ReferenceEquals(ViewModel.Mods.ManagedItems[0], managedItemsBeforeMove[1]) ||
                        !ReferenceEquals(ViewModel.Mods.ManagedItems[1], managedItemsBeforeMove[0]))
                    {
                        throw new InvalidOperationException(
                            "Reordering MOD rows must emit one Move notification and reuse the existing row objects.");
                    }
                    smokePending.IsSelected = false;
                    smokePendingTwo.IsSelected = false;
                    if (!await WaitForSmokeConditionAsync(() =>
                            ViewModel.Mods.ManagedItems.Count == 0 &&
                            !ViewModel.Mods.HasManagedItems &&
                            !ViewModel.Mods.HasInstallCheckText &&
                            saveMods.Visibility == Visibility.Visible &&
                            !saveMods.IsEnabled &&
                            managementEmptyState.Visibility == Visibility.Visible))
                    {
                        throw new InvalidOperationException(
                            "Unchecking local MODs must remove their pending entries and restore the empty state with Save Changes disabled but still visible.");
                    }
                    var detailsProbe = new Controls.PluginDetailsCard();
                    detailsProbe.Show(new PluginDetailsPresentation(
                        "Probe Plugin",
                        "Probe summary",
                        "Probe description",
                        "Probe meta",
                        LauncherLocalization.T("尚未安装"),
                        UserMessageKind.Information,
                        LauncherLocalization.T("版本 1.2.3"),
                        new[] { new PluginDetailBadge(LauncherLocalization.T("插件库")) },
                        new[] { "probe" },
                        new[]
                        {
                            new PluginDetailDependency(
                                LauncherLocalization.T("不兼容"), "Another Mod · =1.0.0", "Probe reason"),
                            new PluginDetailDependency(
                                LauncherLocalization.T("不兼容"), "Third Mod · =2.0.0", "Probe reason")
                        },
                        LauncherLocalization.T("仅安装时检查；下载不会自动带入依赖。"),
                        LauncherLocalization.T("插件库快照"),
                        "1.2.3",
                        LauncherLocalization.T("与当前制品一致"),
                        new[]
                        {
                            new PluginDetailFact(LauncherLocalization.T("版本"), "1.2.3"),
                            new PluginDetailFact(LauncherLocalization.T("大小"), "1.5 MB"),
                            new PluginDetailFact(LauncherLocalization.T("文件"), "probe.fbmod", Monospace: true),
                            new PluginDetailFact("SHA-256", "abc123", Monospace: true)
                        },
                        string.Empty,
                        null,
                        "2027-01-01"),
                        null,
                        _ => { });
                    if (detailsProbe.FindName("VersionTileValue") is not TextBlock versionTile ||
                        !Equals(versionTile.Text, "1.2.3") ||
                        detailsProbe.FindName("SizeTileValue") is not TextBlock sizeTile ||
                        !Equals(sizeTile.Text, "1.5 MB") ||
                        detailsProbe.FindName("UpdatedTileValue") is not TextBlock updatedTile ||
                        !Equals(updatedTile.Text, "2027-01-01") ||
                        detailsProbe.FindName("StateTileValue") is not TextBlock stateTile ||
                        !Equals(stateTile.Text, LauncherLocalization.T("尚未安装")) ||
                        detailsProbe.FindName("DependencyCountText") is not TextBlock dependencyCount ||
                        !Equals(dependencyCount.Text, "2") ||
                        detailsProbe.FindName("DependencyCountCaption") is not TextBlock dependencyCaption ||
                        !Equals(dependencyCaption.Text, LauncherLocalization.T("项不兼容")) ||
                        detailsProbe.FindName("DependencyCountBadgeText") is not TextBlock dependencyBadge ||
                        !Equals(dependencyBadge.Text, LauncherLocalization.F("{0} 项不兼容", 2)) ||
                        detailsProbe.FindName("DependencyTitle") is not TextBlock dependencyTitle ||
                        !Equals(dependencyTitle.Text, LauncherLocalization.T("依赖与兼容")) ||
                        detailsProbe.FindName("TechnicalPanel") is not StackPanel technicalPanel ||
                        technicalPanel.Visibility != Visibility.Visible ||
                        detailsProbe.FindName("TechnicalButton") is not Button technicalButton ||
                        technicalButton.Content is not Grid technicalHeader ||
                        technicalHeader.Margin.Left != technicalPanel.Padding.Left ||
                        technicalHeader.Margin.Right != technicalPanel.Padding.Right)
                    {
                        throw new InvalidOperationException(
                            "The plugin details card must show metric tiles, the dependency risk counter and an expanded technical panel aligned with the facts inset.");
                    }
                }
                if (id == PageIds.ModCatalog)
                {
                    if (shellRoot.FindName("OpenQueueButton") is not Button openQueue ||
                        !ReferenceEquals(openQueue.Command, ViewModel.Catalog.OpenQueueCommand) ||
                        !Equals(openQueue.Content, ViewModel.Catalog.QueueButtonLabel) ||
                        !Equals(AutomationProperties.GetName(openQueue),
                            ViewModel.Catalog.QueueButtonAccessibleName) ||
                        shellRoot.FindName("QueueButtonHost") is not Grid queueButtonHost ||
                        shellRoot.FindName("QueueBadge") is not Border queueBadge ||
                        queueBadge.Visibility != Visibility.Collapsed ||
                        shellRoot.FindName("QueueHitRing") is not Border queueHitRing ||
                        queueHitRing.Visibility != Visibility.Collapsed ||
                        ViewModel.Catalog.HasQueueBadge ||
                        shellRoot.FindName("DownloadFlightLayer") is not Canvas downloadFlightLayer ||
                        downloadFlightLayer.IsHitTestVisible ||
                        shellRoot.FindName("QueuePopupOverlay") is not Grid queueOverlay ||
                        shellRoot.FindName("RefreshCatalogButton") is not Button refreshCatalog ||
                        !ReferenceEquals(refreshCatalog.Command, ViewModel.Catalog.RefreshCommand) ||
                        !Equals(refreshCatalog.Content, ViewModel.Catalog.RefreshLabel) ||
                        shellRoot.FindName("DownloadSelectedButton") is not Button downloadSelected ||
                        !ReferenceEquals(downloadSelected.Command, ViewModel.Catalog.BatchActionCommand) ||
                        shellRoot.FindName("CategoryItems") is not ItemsControl categoryItems ||
                        !ReferenceEquals(categoryItems.ItemsSource, ViewModel.Catalog.Categories) ||
                        shellRoot.FindName("CatalogItems") is not ItemsControl catalogItems ||
                        !ReferenceEquals(catalogItems.ItemsSource, ViewModel.Catalog.Items) ||
                        shellRoot.FindName("CatalogStatusArea") is not Grid catalogStatusArea ||
                        catalogStatusArea.Visibility != Visibility.Collapsed ||
                        ViewModel.Catalog.HasStatusArea ||
                        shellRoot.FindName("FirstPageButton") is not Button firstPage ||
                        !ReferenceEquals(firstPage.Command, ViewModel.Catalog.FirstPageCommand) ||
                        shellRoot.FindName("PreviousPageButton") is not Button previousPage ||
                        !ReferenceEquals(previousPage.Command, ViewModel.Catalog.PreviousPageCommand) ||
                        shellRoot.FindName("NextPageButton") is not Button nextPage ||
                        !ReferenceEquals(nextPage.Command, ViewModel.Catalog.NextPageCommand) ||
                        shellRoot.FindName("LastPageButton") is not Button lastPage ||
                        !ReferenceEquals(lastPage.Command, ViewModel.Catalog.LastPageCommand) ||
                        shellRoot.FindName("CatalogPageText") is not TextBlock catalogPageText ||
                        !Equals(catalogPageText.Text, ViewModel.Catalog.PageText) ||
                        ViewModel.Catalog.PageIndex != 0 || ViewModel.Catalog.PageCount != 1)
                    {
                        throw new InvalidOperationException(
                            "The MOD Catalog page must expose queue, refresh, batch download, pagination and dynamic category/list bindings, and keep its footer status row collapsed while idle.");
                    }
                    if (ModCatalogViewModel.FormatBytes(256) != "256 B" ||
                        ModCatalogViewModel.FormatBytes(512 * 1024) != "512 KB" ||
                        ModCatalogViewModel.FormatBytes(1536 * 1024) != "1.5 MB" ||
                        ModCatalogViewModel.FormatBytes(2 * 1024 * 1024) != "2.0 MB")
                    {
                        throw new InvalidOperationException(
                            "The MOD Catalog must render sizes below 1 MB in KB and keep larger sizes in MB.");
                    }
                    if (ViewModel.Catalog.SortOptions.Count < 2 ||
                        !string.Equals(ViewModel.Catalog.SortOptions[0].Key, "release", StringComparison.Ordinal) ||
                        !string.Equals(ViewModel.Catalog.SelectedSort.Key, "release", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "The MOD Catalog must offer release-package sorting and select it by default.");
                    }
                    ViewModel.Catalog.OpenQueueCommand.Execute(null);
                    if (queueOverlay.Visibility != Visibility.Visible)
                    {
                        throw new InvalidOperationException(
                            "The MOD Catalog queue popup must open from the header command even when the queue is empty.");
                    }
                    ViewModel.Catalog.CloseQueuePopup();
                    if (queueOverlay.Visibility == Visibility.Visible)
                    {
                        throw new InvalidOperationException(
                            "The MOD Catalog queue popup must close when requested.");
                    }
                }
                if (id == PageIds.Settings)
                {
                    var settings = ViewModel.Settings;
                    if (shellRoot.FindName("UnsavedSettingsBanner") is not FrameworkElement unsavedBanner ||
                        typeof(SettingsViewModel).GetProperty("AutoOfflineAfterLaunch") is not null)
                    {
                        throw new InvalidOperationException(
                            "The Settings page must show an unsaved-changes banner and must not expose an auto-offline switch.");
                    }
                    var originalHost = settings.ControlHost;
                    try
                    {
                        settings.ControlHost = originalHost + ".invalid";
                        if (!await WaitForSmokeConditionAsync(() =>
                                settings.HasUnsavedSettings &&
                                settings.UnsavedSettingsCount > 0 &&
                                !string.IsNullOrEmpty(settings.UnsavedSettingsText) &&
                                unsavedBanner.Visibility == Visibility.Visible))
                        {
                            throw new InvalidOperationException(
                                "Editing a Settings field must show the unsaved-changes banner with a non-zero count.");
                        }
                        settings.ControlHost = originalHost;
                        if (!await WaitForSmokeConditionAsync(() =>
                                !settings.HasUnsavedSettings && unsavedBanner.Visibility == Visibility.Collapsed))
                        {
                            throw new InvalidOperationException(
                                "Restoring a Settings field must clear the unsaved-changes banner.");
                        }
                    }
                    finally
                    {
                        settings.ControlHost = originalHost;
                    }
                }
                if (WantsDetail("styles") && (shellRoot.Padding.Left < 28 || shellRoot.Padding.Right < 28))
                    throw new InvalidOperationException($"UI smoke test page '{id}' root or page inset is invalid.");
                if (WantsDetail("styles"))
                    validatedInputCount += ValidateInputTextCentering(view, "shell page '" + id + "'");
                if (id == PageIds.Settings && WantsDetail("settings-layout"))
                {
                    if (shellRoot.FindName("HeaderSaveButton") is not Button headerSave ||
                        !ReferenceEquals(headerSave.Command, ViewModel.Settings.SaveSettingsCommand) ||
                        !Equals(headerSave.Content, ViewModel.Settings.SaveChangesLabel) ||
                        headerSave.HorizontalAlignment != HorizontalAlignment.Right)
                        throw new InvalidOperationException(
                            "The Settings header must keep one right-aligned Save Changes action bound to the shared save command.");
                    if (shellRoot.FindName("ModCatalogRepositoryBox") is not TextBox catalogRepositoryBox ||
                        !Equals(catalogRepositoryBox.Text, ViewModel.Settings.ModCatalogRepositoryUrl) ||
                        shellRoot.FindName("ModCatalogMirrorBox") is not TextBox catalogMirrorBox ||
                        !Equals(catalogMirrorBox.Text, ViewModel.Settings.ModCatalogMirrorUrl) ||
                        shellRoot.FindName("ResetModCatalogRepositoryButton") is not Button resetCatalogRepository ||
                        !ReferenceEquals(resetCatalogRepository.Command,
                            ViewModel.Settings.ResetModCatalogRepositoryCommand) ||
                        shellRoot.FindName("ResetModCatalogMirrorButton") is not Button resetCatalogMirror ||
                        !ReferenceEquals(resetCatalogMirror.Command,
                            ViewModel.Settings.ResetModCatalogMirrorCommand) ||
                        shellRoot.FindName("ModCatalogBranchCombo") is not TongaPilot.Controls.HudComboBox catalogBranch ||
                        !ReferenceEquals(catalogBranch.ItemsSource, ViewModel.Settings.ModCatalogBranchOptions) ||
                        !Equals(catalogBranch.SelectedItem, ViewModel.Settings.ModCatalogBranch) ||
                        shellRoot.FindName("RefreshModCatalogBranchesButton") is not Button refreshCatalogBranches ||
                        !ReferenceEquals(refreshCatalogBranches.Command,
                            ViewModel.Settings.RefreshModCatalogBranchesCommand) ||
                        shellRoot.FindName("ResetModCatalogBranchButton") is not Button resetCatalogBranch ||
                        !ReferenceEquals(resetCatalogBranch.Command,
                            ViewModel.Settings.ResetModCatalogBranchCommand))
                        throw new InvalidOperationException(
                            "The Settings page must expose MOD catalog GitHub/CNB repository fields, a synced branch selector and their reset/refresh actions.");
                    if (shellRoot.FindName("OperationsGrid") is not Grid operationsGrid ||
                        operationsGrid.ColumnDefinitions.Count != 4 ||
                        operationsGrid.RowDefinitions.Count != 2 ||
                        operationsGrid.ColumnSpacing != 12 ||
                        operationsGrid.RowSpacing != 12)
                        throw new InvalidOperationException(
                            "The Settings operations grid must use four equal-width columns, two rows and 12-DIP gaps.");
                    var operationButtons = operationsGrid.Children.OfType<Button>().ToList();
                    if (operationButtons.Count != 8 ||
                        operationButtons.Any(button =>
                            button.HorizontalAlignment != HorizontalAlignment.Stretch ||
                            button.HorizontalContentAlignment != HorizontalAlignment.Left ||
                            Equals(button.Content, ViewModel.Settings.DisconnectLabel)))
                        throw new InvalidOperationException(
                            "The Settings operations grid must have eight stretched, left-aligned buttons and no Disconnect RCON action.");
                    await WaitForSmokeConditionAsync(() =>
                        operationButtons.All(button => button.ActualWidth > 0) &&
                        operationButtons.All(button =>
                            Math.Abs(button.ActualWidth - operationButtons[0].ActualWidth) <= 1));
                    var firstOperationWidth = operationButtons[0].ActualWidth;
                    for (var index = 0; index < operationButtons.Count; index++)
                    {
                        // Star columns round to device pixels, so equal columns can differ by less than one DIP.
                        if (operationButtons[index].ActualWidth <= 0 ||
                            Math.Abs(operationButtons[index].ActualWidth - firstOperationWidth) > 1 ||
                            Grid.GetRow(operationButtons[index]) != index / 4 ||
                            Grid.GetColumn(operationButtons[index]) != index % 4)
                        {
                            var layout = string.Join(", ", operationButtons.Select((button, buttonIndex) =>
                                $"{buttonIndex}:{button.ActualWidth:0.##}@{Grid.GetRow(button)},{Grid.GetColumn(button)}"));
                            throw new InvalidOperationException(
                                "The Settings operations grid did not lay out eight equal-width buttons in four columns and two rows: " + layout);
                        }
                    }
                }
                if (id == PageIds.Start && WantsDetail("release-notes"))
                {
                    if (view.FindName("UpdateNotesView") is not Controls.ReleaseNotesView updateNotesView ||
                        string.IsNullOrEmpty(updateNotesView.PlaceholderText))
                        throw new InvalidOperationException("The start page is missing its structured release-notes view.");

                    var notesSample = ReleaseNotesMarkdown.Parse(
                        "# Tonga-Pilot 1.4.0\n\n## 本次更新\n\n- 支持 **Markdown** 与 `runtime\\` 的显示。\n- 第二项",
                        "1.4.0");
                    var notesProbe = new Controls.ReleaseNotesView
                    {
                        Document = notesSample,
                        PlaceholderText = updateNotesView.PlaceholderText,
                        Opacity = 0,
                        IsHitTestVisible = false
                    };
                    PageHost.Children.Add(notesProbe);
                    try
                    {
                        if (!await WaitForSmokeConditionAsync(() =>
                                notesProbe.RenderedBlockCount == 3 &&
                                notesProbe.RenderedSectionCount == 1 &&
                                notesProbe.RenderedCodeSpanCount == 1 &&
                                notesProbe.ActualHeight > 0))
                            throw new InvalidOperationException(
                                "The release-notes markdown probe did not render its heading, list item and inline code.");
                    }
                    finally
                    {
                        PageHost.Children.Remove(notesProbe);
                    }
                }
                if (id == PageIds.Start && WantsDetail("styles"))
                    await ValidateLaunchHoverAsync(shellRoot);
            }
            MarkPhase("shell-pages");

            if (WantsDetail("popup"))
            {
                LanguageCombo.IsDropDownOpen = true;
                var languagePopup = FindVisualDescendant<Microsoft.UI.Xaml.Controls.Primitives.Popup>(LanguageCombo);
                var languageField = FindVisualDescendantByName<ContentPresenter>(LanguageCombo, "ContentPresenter");
                bool PopupShows(string expected) =>
                    LanguageCombo.IsDropDownOpen &&
                    languagePopup is not null && languagePopup.IsOpen &&
                    languagePopup.VerticalOffset >= LanguageCombo.ActualHeight - 0.5 &&
                    languageField is not null && languageField.Visibility == Visibility.Visible &&
                    languageField.Opacity >= 0.99 && languageField.ActualWidth > 0 &&
                    languageField.Content?.ToString() == expected;

                if (!await WaitForSmokeConditionAsync(() =>
                        PopupShows(LanguageCombo.SelectedItem?.ToString() ?? string.Empty)))
                    throw new InvalidOperationException(
                        "The HUD ComboBox popup must open below the field and keep the selected value visible. " +
                        $"open={languagePopup?.IsOpen} offset={languagePopup?.VerticalOffset} " +
                        $"visibility={languageField?.Visibility} opacity={languageField?.Opacity} width={languageField?.ActualWidth} " +
                        $"content='{languageField?.Content}' selected='{LanguageCombo.SelectedItem}'.");
                var originalLanguageIndex = LanguageCombo.SelectedIndex;
                var alternateLanguageIndex = (originalLanguageIndex + 1) % ViewModel.LanguageOptions.Count;
                var originalOption = ViewModel.LanguageOptions[originalLanguageIndex];
                var alternateOption = ViewModel.LanguageOptions[alternateLanguageIndex];
                LanguageCombo.SelectedIndex = alternateLanguageIndex;
                if (!await WaitForSmokeConditionAsync(() =>
                        LanguageCombo.SelectedIndex == alternateLanguageIndex &&
                        LanguageCombo.SelectedItem?.ToString() == alternateOption.ToString()))
                    throw new InvalidOperationException("The HUD ComboBox did not select the alternate language.");
                LanguageCombo.IsDropDownOpen = false;
                var closedWithAlternate = await WaitForSmokeConditionAsync(() =>
                    !LanguageCombo.IsDropDownOpen &&
                    languagePopup is not null && !languagePopup.IsOpen &&
                    LanguageCombo.SelectedIndex == alternateLanguageIndex &&
                    ViewModel.SelectedLanguage?.Code == alternateOption.Code &&
                    languageField?.Content?.ToString() == alternateOption.ToString());
                if (!closedWithAlternate)
                {
                    if (LanguageCombo.IsDropDownOpen || languagePopup?.IsOpen == true)
                        throw new InvalidOperationException("The HUD ComboBox popup did not close after selecting another item.");
                    throw new InvalidOperationException(
                        "The HUD ComboBox did not apply and display the selected item after closing. " +
                        $"index={LanguageCombo.SelectedIndex}/{alternateLanguageIndex} " +
                        $"language={ViewModel.SelectedLanguage?.Code}/{alternateOption.Code} " +
                        $"content='{languageField?.Content}' expected='{alternateOption}'.");
                }
                LanguageCombo.IsDropDownOpen = true;
                if (!await WaitForSmokeConditionAsync(() => PopupShows(alternateOption.ToString())))
                    throw new InvalidOperationException("The HUD ComboBox must reopen and keep its new selected value after a selection.");
                LanguageCombo.IsDropDownOpen = false;
                if (!await WaitForSmokeConditionAsync(() =>
                        !LanguageCombo.IsDropDownOpen &&
                        languagePopup is not null && !languagePopup.IsOpen))
                    throw new InvalidOperationException("The HUD ComboBox popup did not close on the second attempt.");
                LanguageCombo.SelectedIndex = originalLanguageIndex;
                if (!await WaitForSmokeConditionAsync(() =>
                        LanguageCombo.SelectedIndex == originalLanguageIndex &&
                        ViewModel.SelectedLanguage?.Code == originalOption.Code &&
                        languageField?.Content?.ToString() == originalOption.ToString()))
                    throw new InvalidOperationException("The HUD ComboBox did not switch back to its original selection.");
            }
            MarkPhase("popup");

            // Language switch must be immediate and must not reconstruct pages
            // or discard an in-progress draft held by a page view model.
            var originalLanguage = LauncherLocalization.CurrentLanguage;
            var currentPage = ViewModel.CurrentPageId;
            var settingsVm = ViewModel.Settings;
            var savedDraft = settingsVm.BfvPath;
            var probeDraft = savedDraft + ".smoke-draft";
            settingsVm.BfvPath = probeDraft;
            var english = ViewModel.LanguageOptions.First(option => option.Code == LauncherLocalization.English);
            ViewModel.SelectedLanguage = english;
            if (!await WaitForSmokeConditionAsync(() =>
                    LauncherLocalization.CurrentLanguage == LauncherLocalization.English &&
                    LauncherLocalization.T("设置与诊断") != "设置与诊断"))
                throw new InvalidOperationException("English localization did not load in the UI smoke test within 2 seconds.");
            if (ViewModel.CurrentPageId != currentPage || settingsVm.BfvPath != probeDraft)
                throw new InvalidOperationException("Language switch changed the page or discarded a draft.");
            settingsVm.BfvPath = savedDraft;
            var chinese = ViewModel.LanguageOptions.First(option => option.Code == LauncherLocalization.SimplifiedChinese);
            ViewModel.SelectedLanguage = chinese;
            if (!await WaitForSmokeConditionAsync(() =>
                    LauncherLocalization.CurrentLanguage == LauncherLocalization.SimplifiedChinese))
                throw new InvalidOperationException("The language did not switch back within 2 seconds.");
            if (LauncherLocalization.CurrentLanguage != originalLanguage && originalLanguage == LauncherLocalization.SimplifiedChinese)
                throw new InvalidOperationException("The language did not switch back.");
            if (ViewModel.CurrentPageId != currentPage || settingsVm.BfvPath != savedDraft)
                throw new InvalidOperationException("Language switch back changed the page or draft.");
            MarkPhase("language");

            if (Root.RequestedTheme != ElementTheme.Dark)
                throw new InvalidOperationException("The dark HUD theme was not applied to the root.");
            _context.Log.Info($"UI smoke HUD backdrop: {_themeService.BackdropMode}.");

            // Construct every feature page view without navigating to it or
            // unlocking any feature. This catches XAML/resource failures in
            // the test host without adding any production gate bypass.
            var featurePageCount = 0;
            foreach (var page in ViewModel.Pages.Where(page => page.IsFeaturePage).ToList())
            {
                var featureView = CreateView(page);
                featureView.Opacity = 0;
                featureView.IsHitTestVisible = false;
                PageHost.Children.Add(featureView);
                if (!await WaitForSmokeConditionAsync(() =>
                        featureView.ActualWidth > 0 && featureView.ActualHeight > 0))
                    throw new InvalidOperationException($"Feature page view '{page.PageId}' did not lay out in the smoke host.");
                if (featureView.FindName(GetSmokeRootName(page.PageId)) is not Grid featureRoot)
                    throw new InvalidOperationException($"Feature page view '{page.PageId}' root is invalid.");
                if (WantsDetail("styles"))
                {
                    var consoleAction = featureRoot.FindName("PageConsoleAction") as Controls.PageConsoleAction;
                    if (page.PageId == PageIds.Console)
                    {
                        if (consoleAction is not null)
                            throw new InvalidOperationException("The Console page must not show a duplicate Console header action.");
                    }
                    else if (consoleAction is null ||
                             page is not LocalizedViewModelBase localizedPage ||
                             !ReferenceEquals(consoleAction.Command, localizedPage.OpenConsoleActionCommand) ||
                             !string.Equals(consoleAction.Label, localizedPage.ConsoleActionLabel, StringComparison.Ordinal) ||
                             consoleAction.Visibility != Visibility.Collapsed)
                    {
                        throw new InvalidOperationException(
                            $"Feature page '{page.PageId}' must carry the shared hidden-by-default Console header action.");
                    }
                    if (page.PageId is PageIds.LanRoomDetail or PageIds.LanRoom or PageIds.LanList)
                    {
                        var copyCommand = page switch
                        {
                            LanRoomDetailViewModel vm => vm.CopyShareCodeCommand,
                            LanRoomViewModel vm => vm.CopyShareCodeCommand,
                            LanBrowseViewModel vm => vm.CopyShareCodeCommand,
                            _ => null
                        };
                        var copyLabel = page switch
                        {
                            LanRoomDetailViewModel vm => vm.CopyShareCodeLabel,
                            LanRoomViewModel vm => vm.CopyShareCodeLabel,
                            LanBrowseViewModel vm => vm.CopyShareCodeLabel,
                            _ => null
                        };
                        if (featureRoot.FindName("CopyShareCodeAction") is not Controls.CopyShareCodeAction copyAction ||
                            !ReferenceEquals(copyAction.Command, copyCommand) ||
                            !string.Equals(copyAction.Label, copyLabel, StringComparison.Ordinal))
                            throw new InvalidOperationException(
                                $"LAN page '{page.PageId}' must use the shared copy-icon share-code action.");
                        var disabledBrush =
                            Microsoft.UI.Xaml.Application.Current.Resources["TongaDisabledTextBrush"] as SolidColorBrush;
                        if (copyCommand is not null && !copyCommand.CanExecute(null))
                        {
                            if (disabledBrush is null ||
                                !await WaitForSmokeConditionAsync(() =>
                                    !copyAction.CopyButtonEnabled &&
                                    copyAction.CopyIconBrush is SolidColorBrush iconBrush &&
                                    iconBrush.Color == disabledBrush.Color &&
                                    copyAction.CopyLabelBrush is SolidColorBrush labelBrush &&
                                    labelBrush.Color == disabledBrush.Color))
                            {
                                var iconColor = (copyAction.CopyIconBrush as SolidColorBrush)?.Color;
                                var labelColor = (copyAction.CopyLabelBrush as SolidColorBrush)?.Color;
                                throw new InvalidOperationException(
                                    $"Disabled LAN page '{page.PageId}' share-code action must use the same muted gray as the adjacent disabled action buttons (enabled={copyAction.CopyButtonEnabled}, icon={iconColor?.ToString() ?? "null"}, label={labelColor?.ToString() ?? "null"}, expected={disabledBrush?.Color.ToString() ?? "null"}).");
                            }
                        }
                    }
                }
                if (WantsDetail("styles") && (featureRoot.Padding.Left < 28 || featureRoot.Padding.Right < 28))
                    throw new InvalidOperationException($"Feature page view '{page.PageId}' root or page inset is invalid.");
                if (WantsDetail("styles") &&
                    page.PageId is PageIds.OnlineRoomDetail or PageIds.LanRoomDetail)
                {
                    var bodyName = page.PageId == PageIds.LanRoomDetail
                        ? "LanRoomDetailBody" : "OnlineRoomDetailBody";
                    var secondaryCardName = page.PageId == PageIds.LanRoomDetail
                        ? "BroadcastCard" : "RosterCard";
                    if (featureRoot.RowDefinitions.Count != 2 ||
                        featureRoot.RowDefinitions[1].Height.GridUnitType != GridUnitType.Star ||
                        featureRoot.FindName("PageHeader") is not StackPanel pageHeader ||
                        Grid.GetRow(pageHeader) != 0 ||
                        featureRoot.FindName(bodyName) is not Grid detailBody ||
                        Grid.GetRow(detailBody) != 1 ||
                        detailBody.ColumnDefinitions.Count != 2 ||
                        featureRoot.FindName("LeftColumnScroller") is not ScrollViewer leftScroller ||
                        Grid.GetColumn(leftScroller) != 0 ||
                        leftScroller.VerticalScrollBarVisibility != ScrollBarVisibility.Auto ||
                        leftScroller.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled ||
                        leftScroller.Content is not Controls.WeightedStackPanel leftColumn ||
                        featureRoot.FindName("ParameterCard") is not Controls.HudFrame parameterCard ||
                        featureRoot.FindName(secondaryCardName) is not Controls.HudFrame secondaryCard ||
                        featureRoot.FindName("RulesCard") is not Controls.HudFrame rulesCard ||
                        Grid.GetColumn(rulesCard) != 1 ||
                        rulesCard.HorizontalAlignment == HorizontalAlignment.Left ||
                        rulesCard.VerticalAlignment != VerticalAlignment.Stretch ||
                        rulesCard.Margin != new Thickness(0) ||
                        parameterCard.Margin != new Thickness(0) ||
                        secondaryCard.Margin != new Thickness(0) ||
                        parameterCard.VerticalAlignment != VerticalAlignment.Stretch ||
                        secondaryCard.VerticalAlignment != VerticalAlignment.Stretch ||
                        leftColumn.Children.Count != 2 ||
                        !ReferenceEquals(leftColumn.Children[0], parameterCard) ||
                        !ReferenceEquals(leftColumn.Children[1], secondaryCard) ||
                        Math.Abs(Controls.WeightedStackPanel.GetWeight(parameterCard) - 47) > 0.01 ||
                        Math.Abs(Controls.WeightedStackPanel.GetWeight(secondaryCard) - 53) > 0.01 ||
                        FindVisualDescendant<Controls.RoomRuleBoard>(rulesCard) is not { } rulesBoard ||
                        rulesBoard.FindName("RoomRuleBoardRoot") is not Grid ruleRoot ||
                        ruleRoot.RowDefinitions.Count != 3 ||
                        ruleRoot.RowDefinitions[2].Height.GridUnitType != GridUnitType.Star ||
                        rulesBoard.FindName("RuleHeaderText") is not TextBlock ruleHeader ||
                        rulesBoard.FindName("RuleSourceText") is not TextBlock ruleSource ||
                        rulesBoard.FindName("RuleListScroller") is not ScrollViewer ruleScroller ||
                        Grid.GetRow(ruleHeader) != 0 ||
                        Grid.GetRow(ruleSource) != 1 ||
                        Grid.GetRow(ruleScroller) != 2 ||
                        !ReferenceEquals(ruleHeader.Parent, ruleRoot) ||
                        !ReferenceEquals(ruleSource.Parent, ruleRoot) ||
                        !ReferenceEquals(ruleScroller.Parent, ruleRoot) ||
                        ruleScroller.VerticalScrollBarVisibility != ScrollBarVisibility.Auto ||
                        ruleScroller.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled ||
                        ruleScroller.Content is not Grid ruleColumns ||
                        ruleColumns.ColumnDefinitions.Count != 2)
                        throw new InvalidOperationException(
                            $"The {page.PageId} detail page must pin its page header, stretch both left cards " +
                            "to the shared bottom edge, and keep only the rule list in the right card's scroller.");
                }
                if (WantsDetail("styles") && page.PageId == PageIds.LanRoomDetail)
                {
                    if (featureRoot.FindName("ModCheckStrip") is not Border modCheckStrip ||
                        featureRoot.FindName("ModCheckActionButton") is not Button modCheckAction ||
                        modCheckStrip.Visibility != Visibility.Visible ||
                        modCheckAction.Content is null ||
                        featureRoot.FindName("ModDiffOverlay") is not null)
                    {
                        throw new InvalidOperationException(
                            "The LAN room detail page must host the single MOD list action without the legacy overlay.");
                    }
                }
                if (WantsDetail("styles"))
                    validatedInputCount += ValidateInputTextCentering(featureView, "feature page '" + page.PageId + "'");
                if (WantsDetail("styles") && page.PageId is PageIds.OnlineSetup or PageIds.LanSetup)
                {
                    if (featureRoot.FindName("ActionFooter") is not Border actionFooter ||
                        actionFooter.Child is not Grid actionFooterGrid ||
                        featureRoot.FindName("ActionStatusHost") is not StackPanel actionStatusHost ||
                        featureRoot.FindName("ActionButtonsHost") is not Controls.WrapPanel actionButtonsHost ||
                        featureRoot.FindName("ActionRotationButton") is not Button actionRotationButton ||
                        featureRoot.FindName("ActionCreateButton") is not Button actionCreateButton ||
                        !ReferenceEquals(actionStatusHost.Parent, actionFooterGrid) ||
                        !ReferenceEquals(actionButtonsHost.Parent, actionFooterGrid) ||
                        !ReferenceEquals(actionRotationButton.Parent, actionButtonsHost) ||
                        !ReferenceEquals(actionCreateButton.Parent, actionButtonsHost) ||
                        actionFooter.BorderThickness.Top <= 0 ||
                        actionRotationButton.HorizontalAlignment == HorizontalAlignment.Stretch ||
                        actionCreateButton.HorizontalAlignment == HorizontalAlignment.Stretch)
                        throw new InvalidOperationException(
                            $"The {page.PageId} page must use the separated action footer with natural-width buttons.");
                    if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accentStyle) ||
                        !ReferenceEquals(actionCreateButton.Style, accentStyle) ||
                        ReferenceEquals(actionRotationButton.Style, accentStyle))
                        throw new InvalidOperationException(
                            $"The {page.PageId} page action footer must keep one primary Create action and one secondary rotation action.");
                    if (!await WaitForSmokeConditionAsync(() =>
                            actionFooter.ActualWidth > 0 &&
                            actionButtonsHost.ActualWidth > 0 &&
                            actionRotationButton.ActualWidth > 0 &&
                            actionCreateButton.ActualWidth > 0 &&
                            Math.Abs(actionRotationButton.ActualHeight - actionCreateButton.ActualHeight) <= 0.5))
                        throw new InvalidOperationException(
                            $"The {page.PageId} page action footer buttons did not realize on one row.");
                    var statusRect = actionStatusHost.TransformToVisual(actionFooterGrid).TransformBounds(
                        new Windows.Foundation.Rect(0, 0, actionStatusHost.ActualWidth, actionStatusHost.ActualHeight));
                    var buttonsRect = actionButtonsHost.TransformToVisual(actionFooterGrid).TransformBounds(
                        new Windows.Foundation.Rect(0, 0, actionButtonsHost.ActualWidth, actionButtonsHost.ActualHeight));
                    var sameFooterRow = Grid.GetRow(actionStatusHost) == Grid.GetRow(actionButtonsHost);
                    if (sameFooterRow ? buttonsRect.Left < statusRect.Right - 0.5 : buttonsRect.Top < statusRect.Bottom - 0.5)
                        throw new InvalidOperationException(
                            $"The {page.PageId} page action footer status and buttons must not overlap.");
                }
                if (WantsDetail("styles") && page.PageId == PageIds.LanSetup)
                {
                    if (FindVisualDescendantByName<ContentControl>(featureView, "HostEditorHost") is not { } hostEditorHost ||
                        hostEditorHost.Content is not Controls.HostSettingsEditor hostSettingsEditor ||
                        FindVisualDescendantByName<Controls.WrapPanel>(hostSettingsEditor, "FlagsWrapPanel") is not { } flagsPanel ||
                        Grid.GetColumn(flagsPanel) != 1)
                        throw new InvalidOperationException(
                            "The LAN setup page must keep its cross-subnet switch inside the shared mode-flags field.");
                    var flagLabels = flagsPanel.Children.OfType<CheckBox>()
                        .Select(checkBox => checkBox.Content?.ToString())
                        .ToList();
                    var disablePreRoundIndex = flagLabels.IndexOf("禁用准备阶段");
                    var spectatorIndex = flagLabels.IndexOf("主持者观战");
                    var crossSubnetIndex = flagLabels.IndexOf("允许跨子网联机");
                    if (disablePreRoundIndex < 0 || spectatorIndex <= disablePreRoundIndex ||
                        crossSubnetIndex <= spectatorIndex)
                        throw new InvalidOperationException(
                            "The LAN setup page must append “允许跨子网联机” after the existing mode flags so wrapped rows align with the first flag.");
                }
                if (WantsDetail("styles") && page.PageId is PageIds.LanRoom or PageIds.RoomConsole)
                {
                    if (FindVisualDescendantByName<ContentControl>(featureView, "RosterHost") is not { } rosterHost ||
                        rosterHost.Content is not Controls.PlayerRosterPanel rosterPanel ||
                        rosterPanel.Content is not Grid rosterRoot)
                        throw new InvalidOperationException(
                            $"The {page.PageId} page roster host does not contain the shared player roster panel.");
                    var rosterSplit = rosterRoot.Children.OfType<Grid>()
                        .FirstOrDefault(child => child.Name == "RosterSplitHost");
                    var dockFrame = rosterRoot.Children.OfType<Controls.HudFrame>()
                        .FirstOrDefault(child => child.Name == "PlayerDockFrame");
                    if (rosterSplit is null || dockFrame is null ||
                        rosterSplit.ColumnDefinitions.Count != 3 ||
                        Math.Abs(rosterSplit.ColumnDefinitions[1].Width.Value - 32) > 0.5 ||
                        Grid.GetRow(dockFrame) != 3)
                        throw new InvalidOperationException(
                            $"The {page.PageId} page must keep the center VS rail and bottom member dock.");
                    var teamLists = rosterSplit.Children.OfType<ListView>()
                        .Where(child => child.Name is "Team1List" or "Team2List")
                        .OrderBy(child => Grid.GetColumn(child))
                        .ToList();
                    if (rosterSplit.RowDefinitions.Count != 3 ||
                        rosterSplit.RowDefinitions[2].Height.GridUnitType != GridUnitType.Star ||
                        teamLists.Count != 2 ||
                        teamLists.Any(list => Grid.GetRow(list) != 2 ||
                                              !double.IsNaN(list.Height) ||
                                              list.VerticalAlignment != VerticalAlignment.Stretch))
                        throw new InvalidOperationException(
                            $"The {page.PageId} page must let both team lists fill the star row above the member dock.");
                    var team1Header = rosterPanel.FindName("Team1HeaderGrid") as Grid;
                    var team2Header = rosterPanel.FindName("Team2HeaderGrid") as Grid;
                    var team1Count = rosterPanel.FindName("Team1CountTextBlock") as TextBlock;
                    var team2Count = rosterPanel.FindName("Team2CountTextBlock") as TextBlock;
                    var team1FlagSlot = rosterPanel.FindName("Team1FlagSlot") as Grid;
                    var team2FlagSlot = rosterPanel.FindName("Team2FlagSlot") as Grid;
                    var team1Placeholder = rosterPanel.FindName("Team1FlagPlaceholder") as Grid;
                    var team2Placeholder = rosterPanel.FindName("Team2FlagPlaceholder") as Grid;
                    static bool HasRosterHeaderColumns(Grid? header) =>
                        header is not null &&
                        header.ColumnDefinitions.Count == 4 &&
                        header.ColumnDefinitions[0].Width.GridUnitType == GridUnitType.Star &&
                        Math.Abs(header.ColumnDefinitions[1].Width.Value - 42) < 0.5 &&
                        Math.Abs(header.ColumnDefinitions[2].Width.Value - 42) < 0.5 &&
                        Math.Abs(header.ColumnDefinitions[3].Width.Value - 52) < 0.5;
                    if (!HasRosterHeaderColumns(team1Header) ||
                        !HasRosterHeaderColumns(team2Header) ||
                        team1Count is null || team2Count is null ||
                        Grid.GetColumn(team1Count) != 3 || Grid.GetColumn(team2Count) != 3 ||
                        team1Count.HorizontalAlignment != HorizontalAlignment.Center ||
                        team2Count.HorizontalAlignment != HorizontalAlignment.Center ||
                        team1FlagSlot is null || team2FlagSlot is null ||
                        team1FlagSlot.Width != 22 || team1FlagSlot.Height != 13 ||
                        team2FlagSlot.Width != 22 || team2FlagSlot.Height != 13 ||
                        team1Placeholder is null || team2Placeholder is null)
                        throw new InvalidOperationException(
                            $"The {page.PageId} roster header must align each team count over the latency column and keep a neutral flag placeholder slot.");
                }
                if (WantsDetail("styles") && page.PageId is PageIds.LanRoom or PageIds.RoomConsole)
                {
                    if (featureRoot.FindName("ParametersHost") is not ContentControl parametersHost ||
                        parametersHost.Content is not Controls.RoomParameterCard parameterCard ||
                        parameterCard.Footer is not Controls.RoomRotationQueuePanel ||
                        featureRoot.FindName("RoomToolsGrid") is not Grid roomToolsGrid ||
                        roomToolsGrid.ColumnDefinitions.Count != 3 ||
                        roomToolsGrid.ColumnDefinitions.Any(column => column.Width.GridUnitType != GridUnitType.Star) ||
                        featureRoot.FindName("ServerSettingsToolButton") is not Button serverSettingsToolButton ||
                        featureRoot.FindName("BotBehaviorToolButton") is not Button botBehaviorToolButton ||
                        featureRoot.FindName("ConsoleToolButton") is not Button consoleToolButton ||
                        featureRoot.FindName("AppliedModsButton") is not Button appliedModsButton ||
                        appliedModsButton.Content is null ||
                        featureRoot.FindName("ServerSettingsHintText") is not TextBlock serverSettingsHintText ||
                        featureRoot.FindName("BotBehaviorHintText") is not TextBlock botBehaviorHintText ||
                        featureRoot.FindName("ConsoleHintText") is not TextBlock consoleHintText ||
                        !ReferenceEquals(serverSettingsToolButton.Parent, roomToolsGrid) ||
                        !ReferenceEquals(botBehaviorToolButton.Parent, roomToolsGrid) ||
                        !ReferenceEquals(consoleToolButton.Parent, roomToolsGrid) ||
                        Grid.GetColumn(serverSettingsToolButton) != 0 ||
                        Grid.GetColumn(botBehaviorToolButton) != 1 ||
                        Grid.GetColumn(consoleToolButton) != 2 ||
                        new[] { serverSettingsToolButton, botBehaviorToolButton, consoleToolButton }.Any(button =>
                            button.HorizontalAlignment != HorizontalAlignment.Stretch) ||
                        featureRoot.FindName("RoundActionsGrid") is not Grid roundActionsGrid ||
                        featureRoot.FindName("SaveDefaultsButton") is not Button saveDefaultsButton ||
                        featureRoot.FindName("RotationButton") is not Button rotationButton ||
                        featureRoot.FindName("StartNextRoundButton") is not Button startNextRoundButton ||
                        !ReferenceEquals(saveDefaultsButton.Parent, roundActionsGrid) ||
                        !ReferenceEquals(rotationButton.Parent, roundActionsGrid) ||
                        !ReferenceEquals(startNextRoundButton.Parent, roundActionsGrid) ||
                        Grid.GetColumn(saveDefaultsButton) != 0 ||
                        Grid.GetColumn(rotationButton) != 1 ||
                        new[] { saveDefaultsButton, rotationButton, startNextRoundButton }.Any(button =>
                            button.HorizontalAlignment != HorizontalAlignment.Stretch ||
                            button.HorizontalContentAlignment != HorizontalAlignment.Left) ||
                        Grid.GetColumn(startNextRoundButton) != 2)
                        throw new InvalidOperationException(
                            $"The {page.PageId} room control page must keep three equal-width compact tool tiles, embed the rotation queue in the parameter card, stretch the three left-aligned round actions across equal columns, and keep Game Mode and Maps between the last two actions.");
                }
                if (WantsDetail("styles") && page.PageId == PageIds.AppliedMods)
                {
                    if (featureRoot.FindName("SourceCard") is not Controls.HudFrame ||
                        featureRoot.FindName("ModList") is not ItemsControl ||
                        featureRoot.FindName("DetailsOverlay") is not Grid ||
                        featureRoot.FindName("DetailsCard") is not Controls.PluginDetailsCard)
                    {
                        throw new InvalidOperationException(
                            "The applied MOD page must provide its source card, list, and read-only detail overlay.");
                    }
                }
                if (WantsDetail("styles") && page.PageId == PageIds.LanModList)
                {
                    if (featureRoot.FindName("ModListStatusStrip") is not Border ||
                        featureRoot.FindName("ModListTableCard") is not Controls.HudFrame ||
                        featureRoot.FindName("RecheckModListButton") is not Button ||
                        featureRoot.FindName("DetailsOverlay") is not Grid ||
                        featureRoot.FindName("DetailsCard") is not Controls.PluginDetailsCard)
                    {
                        throw new InvalidOperationException(
                            "The LAN MOD list page must provide its status strip, comparison table, and read-only detail overlay.");
                    }
                }
                if (WantsDetail("styles") && page.PageId == PageIds.Rotation)
                {
                    if (featureView is not RotationPage rotationPage ||
                        featureRoot.FindName("RotationCardsGrid") is not Grid rotationCardsGrid ||
                        double.IsNaN(rotationCardsGrid.Height) || rotationCardsGrid.Height <= 0 ||
                        featureRoot.FindName("RotationDecoration") is not Grid rotationDecoration ||
                        rotationDecoration.IsHitTestVisible ||
                        rotationDecoration.Children.OfType<Viewbox>().SingleOrDefault()?.Child is not Canvas decorationCanvas ||
                        !decorationCanvas.Children.OfType<TextBlock>().Any(text => text.Text == "ROTATION") ||
                        featureRoot.FindName("PrimarySlotGrid") is not Grid primarySlotGrid ||
                        primarySlotGrid.ColumnDefinitions.Count != 3 ||
                        featureRoot.FindName("EditPrimaryButton") is not Button editPrimaryButton ||
                        Grid.GetColumn(editPrimaryButton) != 2 ||
                        editPrimaryButton.VerticalAlignment != VerticalAlignment.Center ||
                        featureRoot.FindName("QueueViewport") is not ScrollViewer queueViewport ||
                        double.IsNaN(queueViewport.Height) || queueViewport.Height <= 0 ||
                        queueViewport.Height >= rotationCardsGrid.Height ||
                        queueViewport.VerticalScrollBarVisibility != ScrollBarVisibility.Auto ||
                        featureRoot.FindName("QueueItemsHost") is not ItemsControl queueItemsHost ||
                        featureRoot.FindName("EmptySlotsHost") is not ItemsControl emptySlotsHost)
                        throw new InvalidOperationException(
                            "The rotation page must keep a fixed card height, bounded queue viewport, static decoration and a right-aligned primary edit action.");
                    var rotationCards = rotationCardsGrid.Children.OfType<Controls.HudFrame>().ToList();
                    var rotationQueue = rotationPage.ViewModel;
                    if (rotationCards.Count != 2 ||
                        rotationQueue.EmptyQueueSlots.Count + Math.Min(rotationQueue.QueueItems.Count, RotationViewModel.VisibleQueueSlots) !=
                        RotationViewModel.VisibleQueueSlots ||
                        !ReferenceEquals(queueItemsHost.ItemsSource, rotationQueue.QueueItems) ||
                        !ReferenceEquals(emptySlotsHost.ItemsSource, rotationQueue.EmptyQueueSlots) ||
                        queueItemsHost.Items.Count != rotationQueue.QueueItems.Count ||
                        emptySlotsHost.Items.Count != rotationQueue.EmptyQueueSlots.Count)
                        throw new InvalidOperationException(
                            "The rotation page must fill visible queue slots with non-queue placeholders.");
                    if (!await WaitForSmokeConditionAsync(() =>
                            rotationCards.All(card => card.ActualHeight > 0) &&
                            rotationCards.All(card => Math.Abs(card.ActualHeight - rotationCardsGrid.Height) <= 1)))
                        throw new InvalidOperationException(
                            "The rotation page cards must stay at the same fixed height.");
                }
                if (WantsDetail("server-rules") && page.PageId == PageIds.ServerSettings)
                {
                    if (featureView is not ServerSettingsPage serverSettingsView)
                        throw new InvalidOperationException(
                            "The server settings page view has an unexpected concrete type.");
                    var serverRules = serverSettingsView.ViewModel.Rules;
                    var rulesBoard = serverSettingsView.RulesBoard;
                    if (featureRoot.FindName("RulesBoardHost") is not ContentControl rulesBoardHost ||
                        !ReferenceEquals(rulesBoardHost.Content, rulesBoard) ||
                        featureRoot.FindName("RulesActionBar") is not Controls.HudFrame rulesActionBar ||
                        featureRoot.FindName("RulesSaveButton") is not Button rulesSaveButton ||
                        featureRoot.FindName("RulesLoadButton") is not Button rulesLoadButton ||
                        featureRoot.FindName("RulesDefaultsButton") is not Button rulesDefaultsButton ||
                        !ReferenceEquals(rulesSaveButton.Command, serverRules.SaveCommand) ||
                        !ReferenceEquals(rulesLoadButton.Command, serverRules.LoadCommand) ||
                        !ReferenceEquals(rulesDefaultsButton.Command, serverRules.RestoreDefaultsCommand))
                        throw new InvalidOperationException(
                            "The server settings page must use the shared rules board and the fixed action bar with bound commands.");
                    if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(
                            "AccentButtonStyle", out var serverRulesAccentStyle) ||
                        !ReferenceEquals(rulesSaveButton.Style, serverRulesAccentStyle) ||
                        ReferenceEquals(rulesLoadButton.Style, serverRulesAccentStyle) ||
                        ReferenceEquals(rulesDefaultsButton.Style, serverRulesAccentStyle))
                        throw new InvalidOperationException(
                            "The server settings action bar must keep one primary Save action.");

                    var boardGrid = rulesBoard.FindName("RulesBoard") as Grid;
                    if (boardGrid is null || boardGrid.ColumnDefinitions.Count != 3)
                        throw new InvalidOperationException(
                            "The server rules board must use three equal-height rule columns.");

                    var serverColumns = new[]
                    {
                        serverRules.RuleColumn1,
                        serverRules.RuleColumn2,
                        serverRules.RuleColumn3
                    };
                    var expectedServerColumns = new[]
                    {
                        (First: ServerSettingGroup.Weapons, Second: ServerSettingGroup.Classes, FirstCount: 13, SecondCount: 4, Total: 17),
                        (First: ServerSettingGroup.Other, Second: ServerSettingGroup.Vehicles, FirstCount: 12, SecondCount: 5, Total: 17),
                        (First: ServerSettingGroup.Gadgets, Second: ServerSettingGroup.Rules, FirstCount: 10, SecondCount: 5, Total: 15)
                    };
                    for (var columnIndex = 0; columnIndex < serverColumns.Length; columnIndex++)
                    {
                        var column = serverColumns[columnIndex];
                        var expected = expectedServerColumns[columnIndex];
                        if (column.First.Group != expected.First ||
                            column.Second.Group != expected.Second ||
                            column.First.TotalCount != expected.FirstCount ||
                            column.Second.TotalCount != expected.SecondCount ||
                            column.TotalCount != expected.Total)
                            throw new InvalidOperationException(
                                $"The server rules column {columnIndex + 1} does not contain the expected category layout.");
                    }
                    var allServerRules = serverColumns
                        .SelectMany(column => column.First.Rules.Concat(column.Second.Rules))
                        .ToList();
                    if (allServerRules.Count != ServerSettingsCatalog.Supported.Count ||
                        allServerRules.Select(item => item.Definition.Key).Distinct(StringComparer.Ordinal).Count() !=
                        ServerSettingsCatalog.Supported.Count)
                        throw new InvalidOperationException(
                            "The server rules board must expose all 49 unique rules at once.");
                    var booleanRuleCount = serverColumns
                        .SelectMany(column => new[] { column.First, column.Second })
                        .Where(section => section.IsBoolean)
                        .Sum(section => section.TotalCount);
                    var percentRuleCount = serverColumns
                        .SelectMany(column => new[] { column.First, column.Second })
                        .Where(section => section.IsPercent)
                        .Sum(section => section.TotalCount);
                    if (booleanRuleCount != 44 || percentRuleCount != 5)
                        throw new InvalidOperationException(
                            "The server rules board must keep 44 boolean rules and five percentage rules.");

                    if (!await WaitForSmokeConditionAsync(() =>
                        {
                            var columnViews = boardGrid.Children.OfType<ContentControl>().Take(3).ToList();
                            if (columnViews.Count != 3 ||
                                columnViews.Any(view => view.ActualWidth <= 0 || view.ActualHeight <= 0))
                                return false;
                            var heights = columnViews.Select(view => view.ActualHeight).ToList();
                            return heights.Max() - heights.Min() <= 1.5 &&
                                   FindVisualDescendants<CheckBox>(rulesBoard).Count(check => check.ActualHeight > 0) ==
                                   booleanRuleCount &&
                                   FindVisualDescendants<Slider>(rulesBoard).Count(slider => slider.ActualHeight > 0) ==
                                   percentRuleCount &&
                                   FindVisualDescendants<NumberBox>(rulesBoard).Count(box => box.ActualHeight > 0) ==
                                   percentRuleCount &&
                                   FindVisualDescendants<TextBlock>(rulesBoard).Count(label =>
                                       label.ActualHeight > 0 &&
                                       string.Equals(label.Tag as string, "PercentSuffix", StringComparison.Ordinal) &&
                                       string.Equals(label.Text, "%", StringComparison.Ordinal)) == percentRuleCount;
                        }))
                        throw new InvalidOperationException(
                            "The server rules board did not realize three equal-height columns with all rule controls.");

                    var ruleColumnViews = boardGrid.Children.OfType<ContentControl>().Take(3).ToList();
                    var ruleColumnHeights = ruleColumnViews.Select(view => view.ActualHeight).ToList();
                    var ruleColumnWidths = ruleColumnViews.Select(view => view.ActualWidth).ToList();
                    if (ruleColumnHeights.Max() - ruleColumnHeights.Min() > 1.5 ||
                        ruleColumnWidths.Max() - ruleColumnWidths.Min() > 1.5 ||
                        ruleColumnHeights.Min() < 180)
                        throw new InvalidOperationException(
                            "The server rules board columns are not equally sized and filled to the page.");

                    var boolRule = serverColumns[0].First.BooleanRules[0];
                    var originalBoolValue = boolRule.BoolValue;
                    var originalPendingCount = serverRules.PendingRuleCount;
                    var originalSummary = serverRules.SummaryText;
                    try
                    {
                        boolRule.BoolValue = !originalBoolValue;
                        if (!await WaitForSmokeConditionAsync(() =>
                                boolRule.IsChanged &&
                                serverRules.PendingRuleCount == originalPendingCount + 1 &&
                                !string.Equals(serverRules.SummaryText, originalSummary, StringComparison.Ordinal)))
                            throw new InvalidOperationException(
                                "Changing a server rule must update its pending state and the board summary.");
                    }
                    finally
                    {
                        boolRule.BoolValue = originalBoolValue;
                    }
                    if (!await WaitForSmokeConditionAsync(() =>
                            !boolRule.IsChanged &&
                            serverRules.PendingRuleCount == originalPendingCount))
                        throw new InvalidOperationException(
                            "Restoring a changed server rule must clear its pending state.");

                    var roundRule = serverColumns[2].Second.PercentRules
                        .First(item => item.Definition.Key == ServerSettingsCatalog.RoundTimeLimitKey);
                    var roundSlider = FindVisualDescendants<Slider>(rulesBoard)
                        .FirstOrDefault(slider =>
                            slider.ActualHeight > 0 &&
                            AutomationProperties.GetName(slider) == roundRule.Title);
                    var roundNumberBox = FindVisualDescendants<NumberBox>(rulesBoard)
                        .FirstOrDefault(box =>
                            box.ActualHeight > 0 &&
                            AutomationProperties.GetName(box) == roundRule.Title);
                    if (roundSlider is null || roundNumberBox is null)
                        throw new InvalidOperationException(
                            "The round-time slider and number box were not realized in the server rules board.");
                    if (roundSlider.TickPlacement != Microsoft.UI.Xaml.Controls.Primitives.TickPlacement.None)
                        throw new InvalidOperationException(
                            "The server-rules slider must not draw external tick chrome that can disturb its measured width.");
                    var originalRoundValue = roundRule.PercentValue;
                    var originalRoundChanged = roundRule.IsChanged;
                    var originalSliderWidth = roundSlider.ActualWidth;
                    try
                    {
                        roundRule.PercentValue = 275;
                        if (!await WaitForSmokeConditionAsync(() =>
                                roundRule.PercentValue == 275 &&
                                Math.Abs(roundSlider.Value - 275) <= 0.01 &&
                                Math.Abs(roundNumberBox.Value - 275) <= 0.01 &&
                                Math.Abs(roundSlider.ActualWidth - originalSliderWidth) <= 1.0))
                            throw new InvalidOperationException(
                                "Updating the round-time value did not keep the slider and number box synchronized.");

                        roundSlider.Value = 320;
                        if (!await WaitForSmokeConditionAsync(() =>
                                roundRule.PercentValue == 320 &&
                                serverRules.RoundTimeLimit == 320 &&
                                Math.Abs(roundNumberBox.Value - 320) <= 0.01 &&
                                Math.Abs(roundSlider.ActualWidth - originalSliderWidth) <= 1.0))
                            throw new InvalidOperationException(
                                "Dragging the round-time slider did not update its number box, draft value or stable width.");

                        roundNumberBox.Value = 175;
                        if (!await WaitForSmokeConditionAsync(() =>
                                roundRule.PercentValue == 175 &&
                                serverRules.RoundTimeLimit == 175 &&
                                Math.Abs(roundSlider.Value - 175) <= 0.01 &&
                                Math.Abs(roundSlider.ActualWidth - originalSliderWidth) <= 1.0))
                            throw new InvalidOperationException(
                                "Editing the round-time number box did not update its slider or draft value.");
                    }
                    finally
                    {
                        roundRule.PercentValue = originalRoundValue;
                    }
                    if (!await WaitForSmokeConditionAsync(() =>
                            roundRule.PercentValue == originalRoundValue &&
                            roundRule.IsChanged == originalRoundChanged &&
                            Math.Abs(roundSlider.Value - originalRoundValue) <= 0.01 &&
                            Math.Abs(roundNumberBox.Value - originalRoundValue) <= 0.01 &&
                            Math.Abs(roundSlider.ActualWidth - originalSliderWidth) <= 1.0))
                        throw new InvalidOperationException(
                            "Restoring the round-time value did not leave the slider, number box and draft synchronized.");

                    var compactRules = new ServerRulesViewModel(_context, compact: true);
                    try
                    {
                        var changedProperties = new List<string?>();
                        PropertyChangedEventHandler handler = (_, args) => changedProperties.Add(args.PropertyName);
                        compactRules.PropertyChanged += handler;
                        var originalCompactRound = compactRules.RoundTimeLimit;
                        compactRules.RoundTimeLimit = originalCompactRound == 200 ? 210 : 200;
                        if (!changedProperties.Contains(nameof(compactRules.RoundTimeLimit)) ||
                            !changedProperties.Contains(nameof(compactRules.RoundTimeText)) ||
                            !changedProperties.Contains(nameof(compactRules.DirtyText)))
                            throw new InvalidOperationException(
                                "The compact server-rules value setter must notify both value bindings and its text binding.");
                        compactRules.RoundTimeLimit = originalCompactRound;
                        compactRules.PropertyChanged -= handler;
                    }
                    finally
                    {
                        compactRules.Dispose();
                    }
                }
                if (WantsDetail("server-rules") && page.PageId is PageIds.OnlineSetup or PageIds.LanSetup)
                {
                    var compactRules = page.PageId == PageIds.OnlineSetup
                        ? ViewModel.Pages.OfType<OnlineHostViewModel>().First().Rules
                        : ViewModel.Pages.OfType<LanHostViewModel>().First().Rules;
                    await VerifyHostSettingsBindingsAsync(featureRoot, compactRules);
                    if (featureRoot.FindName("RulesHost") is not ContentControl rulesHost ||
                        rulesHost.Content is not Controls.ServerRulesPanel compactRulesPanel ||
                        !ReferenceEquals(compactRulesPanel.ViewModel, compactRules) ||
                        compactRulesPanel.FindName("CategoryItems") is not ItemsControl categoryItems ||
                        compactRulesPanel.FindName("SectionItems") is not ItemsControl sectionItems ||
                        compactRulesPanel.FindName("RulesScroller") is not ScrollViewer rulesScroller ||
                        !ReferenceEquals(rulesScroller.Content, sectionItems))
                        throw new InvalidOperationException(
                            $"The {page.PageId} page must host the embedded server rules panel with jump tabs and the grouped rule list.");

                    var expectedSections = new[]
                    {
                        (Group: ServerSettingGroup.Classes, Count: 4),
                        (Group: ServerSettingGroup.Gadgets, Count: 10),
                        (Group: ServerSettingGroup.Other, Count: 12),
                        (Group: ServerSettingGroup.Rules, Count: 5),
                        (Group: ServerSettingGroup.Vehicles, Count: 5),
                        (Group: ServerSettingGroup.Weapons, Count: 13)
                    };
                    if (compactRules.Sections.Count != expectedSections.Length ||
                        compactRules.Categories.Count != expectedSections.Length ||
                        compactRules.Sections.Zip(expectedSections).Any(pair =>
                            pair.First.Group != pair.Second.Group ||
                            pair.First.TotalCount != pair.Second.Count) ||
                        compactRules.Categories.Zip(expectedSections).Any(pair =>
                            pair.First.Group != pair.Second.Group ||
                            pair.First.ItemCount != pair.Second.Count ||
                            !string.Equals(pair.First.CountText, pair.Second.Count.ToString(), StringComparison.Ordinal)))
                        throw new InvalidOperationException(
                            $"The {page.PageId} embedded server rules panel must expose all six categories with their rule counts.");

                    var sectionRules = compactRules.Sections.SelectMany(section => section.Rules).ToList();
                    if (sectionRules.Count != 49 ||
                        sectionRules.Select(item => item.Definition.Key).Distinct(StringComparer.Ordinal).Count() != 49 ||
                        sectionRules.Count(item => item.IsBoolean) != 44 ||
                        sectionRules.Count(item => item.IsPercent) != 5)
                        throw new InvalidOperationException(
                            $"The {page.PageId} embedded server rules panel must expose all 49 unique rules.");

                    if (!await WaitForSmokeConditionAsync(() =>
                        {
                            var categoryTabs = FindVisualDescendants<RadioButton>(categoryItems)
                                .Where(tab => tab.ActualHeight > 0)
                                .ToList();
                            return categoryItems.Items.Count == expectedSections.Length &&
                                   sectionItems.Items.Count == expectedSections.Length &&
                                   categoryTabs.Count == expectedSections.Length &&
                                   categoryTabs.All(tab => tab.Tag is string) &&
                                   FindVisualDescendants<CheckBox>(sectionItems).Count(check => check.ActualHeight > 0) == 44 &&
                                   FindVisualDescendants<Slider>(sectionItems).Count(slider => slider.ActualHeight > 0) == 5 &&
                                   FindVisualDescendants<NumberBox>(sectionItems).Count(box => box.ActualHeight > 0) == 5 &&
                                   FindVisualDescendants<TextBlock>(sectionItems).Count(label =>
                                       label.ActualHeight > 0 &&
                                       string.Equals(label.Tag as string, "PercentSuffix", StringComparison.Ordinal) &&
                                       string.Equals(label.Text, "%", StringComparison.Ordinal)) == 5;
                        }))
                        throw new InvalidOperationException(
                            $"The {page.PageId} embedded server rules panel did not realize all six sections and 49 rule controls.");

                    var sectionsBeforeJump = compactRules.Sections;
                    compactRules.SelectedCategoryIndex = expectedSections.Length - 1;
                    if (!ReferenceEquals(compactRules.Sections, sectionsBeforeJump) ||
                        compactRules.SelectedGroup != ServerSettingGroup.Weapons)
                        throw new InvalidOperationException(
                            $"Jumping between categories on {page.PageId} must keep the full grouped rule list intact.");
                    compactRulesPanel.ScrollToSection(ServerSettingGroup.Weapons, animate: false);
                    if (!await WaitForSmokeConditionAsync(() =>
                        {
                            if (rulesScroller.VerticalOffset <= 0 ||
                                sectionItems.ContainerFromItem(compactRules.Sections[^1]) is not FrameworkElement weaponSection)
                                return false;
                            var top = weaponSection.TransformToVisual(rulesScroller)
                                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                            return top >= -2 && top <= rulesScroller.ViewportHeight;
                        }))
                        throw new InvalidOperationException(
                            $"The {page.PageId} category jump did not scroll the final rule section into view.");
                    compactRules.SelectedCategoryIndex = 0;
                    compactRulesPanel.ScrollToSection(ServerSettingGroup.Classes, animate: false);
                }
                if (WantsDetail("bot-layout") && page.PageId == PageIds.BotBehavior)
                {
                    var botViewModel = ViewModel.BotBehavior;
                    if (featureRoot.FindName("BotComparisonBoard") is not Grid botComparison ||
                        botComparison.ColumnDefinitions.Count != 2 ||
                        featureRoot.FindName("CurrentRows") is not ItemsControl currentRows ||
                        featureRoot.FindName("DraftRows") is not ItemsControl draftRows ||
                        featureRoot.FindName("BotGroupTabs") is not ItemsControl groupTabs ||
                        featureRoot.FindName("BotScopeCombo") is not Controls.HudComboBox)
                        throw new InvalidOperationException(
                            "The Bot behavior page must use the two-pane comparison board with category tabs, scope selector and row lists.");

                    if (botViewModel.GroupTabs.Count != 4 || groupTabs.Items.Count != 4 ||
                        botViewModel.StrategicParameters.Count != 6 || botViewModel.CombatParameters.Count != 5 ||
                        botViewModel.SupportParameters.Count != 5 || botViewModel.SpawnParameters.Count != 4 ||
                        !botViewModel.GroupTabs[0].IsSelected || botViewModel.SelectedGroupIndex != 0)
                        throw new InvalidOperationException(
                            "The Bot behavior page must start on the 6-control category with four category tabs and all 20 controls available.");
                    if (!await WaitForSmokeConditionAsync(() =>
                        FindVisualDescendants<Button>(groupTabs).Count(button => button.ActualWidth > 0) == 4))
                        throw new InvalidOperationException("The four Bot behavior category tabs did not realize.");

                    var groupCounts = new[] { 6, 5, 5, 4 };
                    for (var groupIndex = 0; groupIndex < groupCounts.Length; groupIndex++)
                    {
                        var expectedCount = groupCounts[groupIndex];
                        botViewModel.GroupTabs[groupIndex].SelectCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var currentRowsNow = FindVisualDescendants<Border>(currentRows)
                                    .Where(row => row.Name == "BotCurrentRow" && row.ActualHeight > 0).ToList();
                                var draftRowsNow = FindVisualDescendants<Border>(draftRows)
                                    .Where(row => row.Name == "BotDraftRow" && row.ActualHeight > 0).ToList();
                                return botViewModel.SelectedGroupIndex == groupIndex &&
                                       botViewModel.GroupTabs.Count(tab => tab.IsSelected) == 1 &&
                                       botViewModel.GroupTabs[groupIndex].IsSelected &&
                                       currentRows.Items.Count == expectedCount && draftRows.Items.Count == expectedCount &&
                                       botViewModel.VisibleParameters.Count == expectedCount &&
                                       currentRowsNow.Count == expectedCount && draftRowsNow.Count == expectedCount &&
                                       FindVisualDescendants<Slider>(draftRows).Count(slider => slider.ActualHeight > 0) == expectedCount;
                            }))
                            throw new InvalidOperationException(
                                $"The Bot behavior category {groupIndex + 1} did not realize its current and draft rows.");
                    }
                    botViewModel.GroupTabs[0].SelectCommand.Execute(null);
                    if (!await WaitForSmokeConditionAsync(() =>
                        botViewModel.SelectedGroupIndex == 0 && currentRows.Items.Count == 6 && draftRows.Items.Count == 6))
                        throw new InvalidOperationException("The Bot behavior category tabs did not switch back to the first category.");

                    var firstBotParameter = botViewModel.StrategicParameters[0];
                    if (firstBotParameter.CurrentValueText != "50" || firstBotParameter.DraftValueText != "50" ||
                        firstBotParameter.IsChanged)
                        throw new InvalidOperationException("The Bot behavior board must start with matching current and draft values.");
                    try
                    {
                        firstBotParameter.SliderValue = 72;
                        if (firstBotParameter.CurrentValueText != "50" ||
                            firstBotParameter.DraftValueText != "72" ||
                            firstBotParameter.DeltaText != "+22" ||
                            !firstBotParameter.IsChanged ||
                            !firstBotParameter.EffectText.Contains("提高后", StringComparison.Ordinal) ||
                            botViewModel.PendingCount != 1 || !botViewModel.HasPendingChanges)
                            throw new InvalidOperationException(
                                "Adjusting a Bot behavior slider must only change the draft and show its pending delta.");
                        firstBotParameter.SliderValue = 50;
                        if (firstBotParameter.IsChanged || botViewModel.HasPendingChanges || botViewModel.PendingCount != 0)
                            throw new InvalidOperationException(
                                "Returning a Bot behavior slider to its current value must clear the pending state.");
                        firstBotParameter.SliderValue = 72;
                        botViewModel.DiscardCommand.Execute(null);
                        firstBotParameter = botViewModel.StrategicParameters[0];
                        if (firstBotParameter.CurrentValueText != "50" ||
                            firstBotParameter.DraftValueText != "50" ||
                            firstBotParameter.IsChanged || botViewModel.PendingCount != 0)
                            throw new InvalidOperationException(
                                "Discard changes must restore the draft from the read-only current value.");
                    }
                    finally
                    {
                        if (botViewModel.HasPendingChanges)
                            botViewModel.DiscardCommand.Execute(null);
                    }

                    var originalBotDirectory = botViewModel.InstanceDirectory;
                    var botProbeRoot = Path.Combine(Path.GetTempPath(),
                        "TongaPilot.BotLayoutSmoke." + Guid.NewGuid().ToString("N"));
                    WriteSmokeBotPluginFixture(botProbeRoot);
                    try
                    {
                        botViewModel.InstanceDirectory = botProbeRoot;
                        firstBotParameter = botViewModel.StrategicParameters[0];
                        firstBotParameter.SliderValue = 72;
                        if (!botViewModel.BehaviorSlidersAvailable)
                            throw new InvalidOperationException(
                                "The Bot behavior smoke plugin must expose the paired behavior-control interface.");
                        if (!botViewModel.CanApplyNow || !botViewModel.ApplyCommand.CanExecute(null) ||
                            firstBotParameter.CurrentValueText != "50" ||
                            firstBotParameter.DraftValueText != "72")
                            throw new InvalidOperationException(
                                "A pending Bot behavior edit must leave the current value unchanged before Save and apply.");
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var saved = botViewModel.StrategicParameters[0];
                                return botViewModel.PendingCount == 0 &&
                                       saved.CurrentValueText == "72" &&
                                       saved.DraftValueText == "72" &&
                                       !saved.IsChanged;
                            }))
                            throw new InvalidOperationException(
                                "Saving the Bot behavior profile without a room must synchronize current values after success.");

                        botViewModel.SelectedScopeIndex = 1;
                        if (!await WaitForSmokeConditionAsync(() =>
                                botViewModel.CurrentScope == "team1" &&
                                botViewModel.StrategicParameters[0].CurrentValueText == "72"))
                            throw new InvalidOperationException("The Bot behavior team scope did not open with its own current value.");
                        var allyAttack = botViewModel.StrategicParameters[0];
                        allyAttack.SliderValue = 90;
                        if (!botViewModel.CanApplyNow || allyAttack.CurrentValueText != "72")
                            throw new InvalidOperationException("A team-only Bot behavior edit must keep the current value until save.");
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var saved = botViewModel.StrategicParameters[0];
                                return botViewModel.CurrentScope == "team1" && botViewModel.PendingCount == 0 &&
                                       saved.CurrentValueText == "90" && saved.DraftValueText == "90" &&
                                       saved.IsTeamIndependent && !saved.IsMixed &&
                                       botViewModel.DraftPaneNote.Contains("队伍 1", StringComparison.Ordinal);
                            }))
                            throw new InvalidOperationException("Saving a Team 1-only Bot behavior value did not mark the team-specific current value.");
                        botViewModel.SelectedScopeIndex = 2;
                        if (!await WaitForSmokeConditionAsync(() =>
                                botViewModel.CurrentScope == "team2" &&
                                botViewModel.StrategicParameters[0].CurrentValueText == "72"))
                            throw new InvalidOperationException("The other Bot behavior team scope must keep its own current value.");
                        botViewModel.StrategicParameters[0].SliderValue = 60;
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var saved = botViewModel.StrategicParameters[0];
                                return botViewModel.CurrentScope == "team2" && botViewModel.PendingCount == 0 &&
                                       saved.CurrentValueText == "60" && saved.IsTeamIndependent &&
                                       botViewModel.DraftPaneNote.Contains("队伍 2", StringComparison.Ordinal);
                            }))
                            throw new InvalidOperationException("Saving a Team 2-only Bot behavior value did not keep the team scopes independent.");
                        botViewModel.SelectedScopeIndex = 0;
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var item = botViewModel.StrategicParameters[0];
                                return botViewModel.CurrentScope == "all" && item.IsMixed &&
                                       item.CurrentValueText == "—" && item.CurrentValueNote == "双方不一致" &&
                                       item.HasCurrentValueNote && item.DraftStateLabel == "统一为" &&
                                       item.DraftValueText == "72" && item.DeltaText.Length == 0 && !item.IsChanged &&
                                       botViewModel.PendingCount == 0 &&
                                       botViewModel.DraftPaneNote.Contains("双方统一", StringComparison.Ordinal);
                            }))
                            throw new InvalidOperationException(
                                "The both-teams scope must hide an inconsistent current value while keeping the target draft editable.");
                        var mixedAttack = botViewModel.StrategicParameters[0];
                        mixedAttack.SliderValue = 75;
                        if (!mixedAttack.IsChanged || mixedAttack.CurrentValueText != "—" ||
                            mixedAttack.DraftValueText != "75" || mixedAttack.DeltaText.Length != 0 ||
                            mixedAttack.AfterSaveText != "保存后双方 → 75" || botViewModel.PendingCount != 1)
                            throw new InvalidOperationException(
                                "Adjusting a mixed Bot behavior target must stay pending without revealing a shared current value or delta.");
                        mixedAttack.SliderValue = 72;
                        if (!mixedAttack.IsChanged || botViewModel.PendingCount != 1 ||
                            mixedAttack.CurrentValueText != "—" || mixedAttack.DraftValueText != "72")
                            throw new InvalidOperationException(
                                "A mixed target must remain pending when it returns to the original all-teams draft baseline.");
                        mixedAttack.SliderValue = 75;
                        if (!botViewModel.CanApplyNow)
                            throw new InvalidOperationException("A mixed both-teams target must be applicable.");
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var saved = botViewModel.StrategicParameters[0];
                                return botViewModel.CurrentScope == "all" && botViewModel.PendingCount == 0 &&
                                       !saved.IsMixed && !saved.IsChanged && saved.CurrentValueText == "75" &&
                                       saved.DraftValueText == "75" && !saved.HasCurrentValueNote &&
                                       saved.DraftStateLabel == "调整后";
                            }))
                            throw new InvalidOperationException(
                                "Saving a mixed both-teams target must reveal the new shared current value only after success.");
                        botViewModel.SelectedScopeIndex = 1;
                        await WaitForSmokeConditionAsync(() => botViewModel.CurrentScope == "team1");
                        botViewModel.StrategicParameters[0].SliderValue = 80;
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                                botViewModel.CurrentScope == "team1" &&
                                botViewModel.StrategicParameters[0].CurrentValueText == "80" &&
                                botViewModel.PendingCount == 0))
                            throw new InvalidOperationException("Could not set the first team to the common override value.");
                        botViewModel.SelectedScopeIndex = 2;
                        await WaitForSmokeConditionAsync(() => botViewModel.CurrentScope == "team2");
                        botViewModel.StrategicParameters[0].SliderValue = 80;
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                                botViewModel.CurrentScope == "team2" &&
                                botViewModel.StrategicParameters[0].CurrentValueText == "80" &&
                                botViewModel.PendingCount == 0))
                            throw new InvalidOperationException("Could not set the second team to the common override value.");
                        botViewModel.SelectedScopeIndex = 0;
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var common = botViewModel.StrategicParameters[0];
                                return botViewModel.CurrentScope == "all" && common.CurrentValueText == "80" &&
                                       common.DraftValueText == "80" && Math.Abs(common.SliderValue - 80) < 0.01 &&
                                       !common.IsMixed && !common.IsTeamIndependent && !common.IsChanged &&
                                       botViewModel.PendingCount == 0;
                            }))
                            throw new InvalidOperationException(
                                "Equal team overrides must show their common effective current value instead of the global value.");

                        botViewModel.RestoreDefaultsCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var rows = botViewModel.StrategicParameters;
                                return botViewModel.CurrentScope == "all" && botViewModel.PendingCount == 1 &&
                                       rows.Count == 6 && rows[0].IsChanged && rows[0].DraftValueText == "50" &&
                                       rows.Skip(1).All(row => !row.IsChanged) &&
                                       botViewModel.StatusText.Contains("待保存", StringComparison.Ordinal);
                            }))
                            throw new InvalidOperationException(
                                "Restoring defaults must mark only values that differ from the current effective values as pending.");
                        botViewModel.ApplyCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                                botViewModel.PendingCount == 0 &&
                                botViewModel.StrategicParameters[0].CurrentValueText == "50" &&
                                !botViewModel.StrategicParameters[0].IsChanged))
                            throw new InvalidOperationException("Saving restored defaults did not synchronize the current values.");
                        botViewModel.RestoreDefaultsCommand.Execute(null);
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                var rows = botViewModel.StrategicParameters;
                                return botViewModel.CurrentScope == "all" && botViewModel.PendingCount == 0 &&
                                       rows.All(row => !row.IsChanged) &&
                                       botViewModel.StatusText.Contains("没有需要保存", StringComparison.Ordinal);
                            }))
                            throw new InvalidOperationException(
                                "Restoring defaults when every effective value already matches must leave no pending changes.");
                    }
                    finally
                    {
                        botViewModel.InstanceDirectory = originalBotDirectory;
                        try { Directory.Delete(botProbeRoot, recursive: true); } catch { }
                    }
                }
                if (WantsDetail("main-menu") && page.PageId == PageIds.MainMenu)
                {
                    if (featureRoot.FindName("BotBehaviorButton") is not Button botBehaviorButton ||
                        featureRoot.FindName("ModListButton") is not Button modListButton ||
                        modListButton.Parent is not StackPanel toolsPanel)
                    {
                        throw new InvalidOperationException(
                            "The main-menu MOD list button must be present beside Bot Behavior.");
                    }
                    var toolButtons = toolsPanel.Children.OfType<Button>().ToList();
                    if (toolButtons.Count != 4 ||
                        !ReferenceEquals(toolButtons[0], botBehaviorButton) ||
                        !ReferenceEquals(toolButtons[1], modListButton) ||
                        modListButton.Height != botBehaviorButton.Height ||
                        modListButton.Padding != botBehaviorButton.Padding ||
                        modListButton.FontSize != botBehaviorButton.FontSize ||
                        modListButton.HorizontalAlignment != botBehaviorButton.HorizontalAlignment)
                    {
                        throw new InvalidOperationException(
                            "The main-menu MOD list button must follow Bot Behavior with the same tool-button style.");
                    }
                    if (featureRoot.FindName("OnlineTheaterFrame") is not Controls.HudFrame ||
                        featureRoot.FindName("LanTheaterFrame") is not Controls.HudFrame ||
                        featureRoot.FindName("OnlineCreateButton") is not Controls.TheaterActionButton onlineCreate ||
                        featureRoot.FindName("OnlineJoinButton") is not Controls.TheaterActionButton onlineJoin ||
                        featureRoot.FindName("LanCreateButton") is not Controls.TheaterActionButton lanCreate ||
                        featureRoot.FindName("LanBrowseButton") is not Controls.TheaterActionButton lanBrowse)
                        throw new InvalidOperationException("The dual-theater main menu is missing its theater frames or action buttons.");

                    var actionButtonChecks = new (Controls.TheaterActionButton Button, string HoverBackgroundKey, string HoverBorderKey)[]
                    {
                        (onlineCreate, "TongaTheaterOnlinePrimaryHoverBrush", "TongaTheaterOnlineAccentBrush"),
                        (onlineJoin, "TongaTheaterOnlineSecondaryHoverBrush", "TongaTheaterOnlineAccentBrush"),
                        (lanCreate, "TongaTheaterLanPrimaryHoverBrush", "TongaTheaterLanAccentBrush"),
                        (lanBrowse, "TongaTheaterLanSecondaryHoverBrush", "TongaTheaterLanAccentBrush"),
                    };
                    foreach (var actionCheck in actionButtonChecks)
                    {
                        if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(
                                actionCheck.HoverBackgroundKey, out var hoverBackground) ||
                            !Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(
                                actionCheck.HoverBorderKey, out var hoverBorder) ||
                            !ReferenceEquals(actionCheck.Button.HoverBackground, hoverBackground) ||
                            !ReferenceEquals(actionCheck.Button.HoverBorderBrush, hoverBorder))
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' does not use its full-surface hover brushes.");

                        Controls.HudFrame? hoverSurface = null;
                        Controls.HudFrame? actionBorder = null;
                        Grid? actionRoot = null;
                        if (!await WaitForSmokeConditionAsync(() =>
                            {
                                hoverSurface = FindVisualDescendantByName<Controls.HudFrame>(
                                    actionCheck.Button, "ActionHoverSurface");
                                actionBorder = FindVisualDescendantByName<Controls.HudFrame>(
                                    actionCheck.Button, "ActionBorder");
                                actionRoot = FindVisualDescendantByName<Grid>(
                                    actionCheck.Button, "ActionRoot");
                                return hoverSurface is not null && actionBorder is not null &&
                                       actionRoot is not null && hoverSurface.ActualWidth > 0 &&
                                       actionBorder.ActualWidth > 0;
                            }))
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' did not realize its hover surface.");

                        var realizedHoverSurface = hoverSurface;
                        var realizedHoverRoot = actionRoot;
                        if (realizedHoverSurface is null || realizedHoverRoot is null)
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' has an incomplete hover template.");

                        var hoverOffset = realizedHoverSurface.TransformToVisual(actionCheck.Button)
                            .TransformPoint(new Windows.Foundation.Point(0, 0));
                        if (Math.Abs(realizedHoverSurface.ActualWidth - actionCheck.Button.ActualWidth) > 0.5 ||
                            Math.Abs(realizedHoverSurface.ActualHeight - actionCheck.Button.ActualHeight) > 0.5 ||
                            Math.Abs(hoverOffset.X) > 0.5 || Math.Abs(hoverOffset.Y) > 0.5 ||
                            FindVisualDescendantByName<FrameworkElement>(
                                actionCheck.Button, "ActionStateOverlay") is not null)
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' still draws its hover face inside the padded content.");

                        if (!VisualStateManager.GoToState(actionCheck.Button, "PointerOver", false) ||
                            !await WaitForSmokeConditionAsync(() => realizedHoverSurface.Opacity >= 0.99))
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' did not show its whole-surface hover state.");
                        if (!VisualStateManager.GoToState(actionCheck.Button, "Pressed", false) ||
                            !await WaitForSmokeConditionAsync(() =>
                                realizedHoverSurface.Opacity <= 0.01 && realizedHoverRoot.Opacity <= 0.87))
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' does not keep a distinct pressed state.");
                        if (!VisualStateManager.GoToState(actionCheck.Button, "Normal", false) ||
                            !await WaitForSmokeConditionAsync(() =>
                                realizedHoverSurface.Opacity <= 0.01 && realizedHoverRoot.Opacity >= 0.99))
                            throw new InvalidOperationException(
                                $"The main-menu action button '{actionCheck.Button.Name}' did not restore its normal state.");
                    }
                }
                if (WantsDetail("styles") && page.PageId == PageIds.OnlineList &&
                    ViewModel.Pages.OfType<OnlineServersViewModel>().FirstOrDefault() is { } onlineServersSmoke)
                {
                    var natProbeRow = new ServerRowViewModel(new ServerInfo { Id = 1, Name = "NAT probe", NatType = 3 });
                    var errorBrush = Microsoft.UI.Xaml.Application.Current.Resources["TongaErrorBrush"];
                    onlineServersSmoke.PageItems.Add(natProbeRow);
                    try
                    {
                        if (!await WaitForSmokeConditionAsync(() =>
                                FindVisualDescendant<Controls.NatSignalIndicator>(featureView) is { } indicator &&
                                indicator.NatType == 3 &&
                                indicator.VisibleBarCount == 1 &&
                                !indicator.ShowsMissing &&
                                ReferenceEquals(indicator.BarBrush, errorBrush) &&
                                indicator.ActualHeight > 0))
                            throw new InvalidOperationException(
                                "The online server list must render NAT type 3 as one red signal bar.");
                    }
                    finally
                    {
                        onlineServersSmoke.PageItems.Remove(natProbeRow);
                    }
                }
                if (WantsDetail("styles") && page.PageId == PageIds.BotBehavior)
                {
                    var spawnProbeViewModel = ViewModel.BotBehavior;
                    spawnProbeViewModel.GroupTabs[3].SelectCommand.Execute(null);
                    if (!await WaitForSmokeConditionAsync(() =>
                            spawnProbeViewModel.SelectedGroupIndex == 3 &&
                            spawnProbeViewModel.VisibleParameters.Count(parameter => parameter.IsSeconds) > 0 &&
                            FindVisualDescendants<TextBox>(featureView).Count(textBox =>
                                textBox.ActualWidth > 0 && textBox.ActualHeight > 0) ==
                            spawnProbeViewModel.VisibleParameters.Count(parameter => parameter.IsSeconds)))
                        throw new InvalidOperationException(
                            "The Bot behavior spawn category did not realize its compact seconds inputs.");
                    validatedInputCount += ValidateInputTextCentering(featureView, "Bot behavior spawn category");
                    spawnProbeViewModel.GroupTabs[0].SelectCommand.Execute(null);
                    if (!await WaitForSmokeConditionAsync(() =>
                            spawnProbeViewModel.SelectedGroupIndex == 0 &&
                            FindVisualDescendants<TextBox>(featureView).All(textBox => textBox.ActualHeight <= 0)))
                        throw new InvalidOperationException(
                            "The Bot behavior smoke probe did not restore the first category after checking the compact inputs.");
                }
                PageHost.Children.Remove(featureView);
                featurePageCount++;
            }
            AssertPageCallbackWiring();
            _context.Log.Info($"UI smoke test constructed {featurePageCount} feature page views without unlocking or navigating to them.");
            if (WantsDetail("styles") && validatedInputCount == 0)
                throw new InvalidOperationException("The UI smoke input alignment check did not find any realized input controls.");
            MarkPhase("feature-views");

            if (WantsDetail("lan-mode") && ViewModel.Pages.OfType<LanHostViewModel>().FirstOrDefault() is { } hostSmoke)
            {
                var host = hostSmoke.Host;
                var originalMode = host.Mode;
                var originalMap = host.Level;
                var originalGroup = host.SelectedGroupIndex;
                var singleGroup = -1;
                var multiGroup = -1;
                for (var index = 0; index < BattlefieldModeCatalog.Groups.Count; index++)
                {
                    if (BattlefieldModeCatalog.Groups[index].Modes.Count == 1)
                        singleGroup = singleGroup < 0 ? index : singleGroup;
                    else
                        multiGroup = multiGroup < 0 ? index : multiGroup;
                }
                if (singleGroup < 0 || multiGroup < 0)
                    throw new InvalidOperationException("The game-mode placeholder smoke check needs both single- and multi-variant groups.");
                host.SelectedGroupIndex = multiGroup;
                if (!host.HasModeVariants || host.ModeChoices.Count <= 1)
                    throw new InvalidOperationException("A multi-variant game mode must keep its secondary selector visible.");
                host.SelectedGroupIndex = singleGroup;
                if (host.HasModeVariants || host.ModeChoices.Count != 1)
                    throw new InvalidOperationException("A single-variant game mode must show the dash placeholder instead of a duplicate selector.");
                host.SelectModeAndMap(originalMode, originalMap);
                if (host.SelectedGroupIndex != originalGroup || host.Mode != originalMode || host.Level != originalMap)
                    throw new InvalidOperationException("The game-mode placeholder smoke check did not restore the original selection.");
            }
            MarkPhase("lan-mode");

            if (_launch.SmokeDpiTransition)
            {
                var size = _appWindow.Size;
                _appWindow.Resize(new SizeInt32(Math.Max(900, size.Width - 180), Math.Max(640, size.Height - 100)));
                await Task.Delay(150);
                if (Root.ActualWidth <= 0 || Root.ActualHeight <= 0)
                    throw new InvalidOperationException("The window resize smoke check failed.");
                _appWindow.Resize(size);
                await Task.Delay(100);
                _context.Log.Info("UI smoke DPI/resize transition checked through a window resize; no secondary-DPI display move was performed.");
                MarkPhase("dpi");
            }

            if (!string.IsNullOrWhiteSpace(_launch.SmokeReviewDirectory))
                await CaptureModReviewAsync(_launch.SmokeReviewDirectory);

            var detailLabel = fullProfile
                ? "all"
                : detailGroups.Count == 0 ? "none" : string.Join("+", detailGroups.OrderBy(group => group, StringComparer.Ordinal));
            _context.Log.Info(
                $"UI smoke test passed (profile={(fullProfile ? "full" : "core")}, detail={detailLabel}, shell pages={requested.Length}): " +
                $"WinUI 3 window, localization, theme and close flow checked, input alignment controls={validatedInputCount}; " +
                $"elapsed={smokeWatch.ElapsedMilliseconds}ms; " +
                string.Join(", ", timings) + ".");
            Environment.ExitCode = 0;
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            _context.Log.Error(
                $"UI smoke test failed after {smokeWatch.ElapsedMilliseconds} ms ({string.Join(", ", timings)}): " + ex);
        }
        finally
        {
            CloseFromSmoke();
        }
    }

    private void AssertPageCallbackWiring()
    {
        var navigateProperties = 0;
        foreach (var page in ViewModel.Pages)
        {
            if (page is LocalizedViewModelBase localized && localized.OpenConsoleRequested is null)
                throw new InvalidOperationException(
                    $"UI smoke test page '{page.PageId}' has no console navigation callback wired.");
            var navigation = page.GetType().GetProperty("NavigateRequested");
            if (navigation is null)
                continue;
            navigateProperties++;
            if (navigation.PropertyType != typeof(Func<string, Task>) || navigation.GetValue(page) is null)
                throw new InvalidOperationException(
                    $"UI smoke test page '{page.PageId}' has no navigation callback wired.");
        }
        if (navigateProperties == 0)
            throw new InvalidOperationException(
                "The UI smoke test did not find any page navigation callbacks to verify.");
    }

    private async Task ValidateLaunchHoverAsync(Grid startRoot)
    {
        if (startRoot.FindName("LaunchFrame") is not Grid launchFrame ||
            startRoot.FindName("LaunchMainButton") is not Controls.LaunchSegmentButton launchMain ||
            startRoot.FindName("LaunchMenuButton") is not Controls.LaunchSegmentButton launchMenu)
            throw new InvalidOperationException(
                "The start page must expose a grid-hosted split launch button with two LaunchSegmentButton parts.");
        if (!Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("TongaPlainButton", out var plainButtonResource) ||
            plainButtonResource is not Style plainButtonStyle)
            throw new InvalidOperationException("The borderless TongaPlainButton style is missing.");
        if (ReferenceEquals(launchMain.Style, plainButtonStyle) ||
            ReferenceEquals(launchMenu.Style, plainButtonStyle))
            throw new InvalidOperationException(
                "The launch split button must not use the borderless, stateless TongaPlainButton template.");

        var resources = Microsoft.UI.Xaml.Application.Current.Resources;
        if (resources["TongaPrimaryBrush"] is not Brush primaryBackground ||
            resources["TongaPrimaryHoverBrush"] is not Brush hoverBackground ||
            resources["TongaPrimaryPressedBrush"] is not Brush pressedBackground ||
            resources["TongaAccentBorderBrush"] is not Brush accentBorder ||
            resources["TongaAccentHoverBrush"] is not Brush accentHover ||
            resources["TongaTextPrimaryBrush"] is not Brush textPrimary ||
            resources["TongaDisabledTextBrush"] is not Brush disabledText)
            throw new InvalidOperationException("The launch hover or disabled brushes are missing.");
        if (!ReferenceEquals(launchMain.HoverBackground, hoverBackground) ||
            !ReferenceEquals(launchMenu.HoverBackground, hoverBackground) ||
            launchMain.CutTopLeft != 11 || launchMain.CutBottomRight != 0 ||
            launchMenu.CutTopLeft != 0 || launchMenu.CutBottomRight != 11)
            throw new InvalidOperationException(
                "The two launch segments lost their primary hover background, chamfer or cutout.");
        if (startRoot.FindName("LaunchSurfaceNormal") is not Controls.HudFrame launchSurfaceNormal ||
            startRoot.FindName("LaunchSurfaceDisabled") is not Controls.HudFrame launchSurfaceDisabled)
            throw new InvalidOperationException(
                "The launch split button must use one continuous normal frame and one continuous disabled frame.");
        if (launchSurfaceNormal.IsHitTestVisible || launchSurfaceDisabled.IsHitTestVisible ||
            Grid.GetColumnSpan(launchSurfaceNormal) != 3 || Grid.GetColumnSpan(launchSurfaceDisabled) != 3 ||
            launchSurfaceNormal.Cut != 11 || launchSurfaceDisabled.Cut != 11 ||
            launchSurfaceNormal.ShowDecorations || launchSurfaceDisabled.ShowDecorations)
            throw new InvalidOperationException(
                "The launch outer frames must span both launch segments and the divider without adding hit targets or inner decorations.");

        static bool BrushesEqual(Brush? actual, Brush? expected) =>
            ReferenceEquals(actual, expected) ||
            actual is SolidColorBrush actualSolid && expected is SolidColorBrush expectedSolid &&
            actualSolid.Color == expectedSolid.Color;

        static bool ColorEquals(Brush? actual, byte a, byte r, byte g, byte b) =>
            actual is SolidColorBrush brush && brush.Color == Windows.UI.Color.FromArgb(a, r, g, b);

        if (!BrushesEqual(launchSurfaceNormal.Fill, primaryBackground) ||
            !BrushesEqual(launchSurfaceNormal.Stroke, accentBorder) ||
            !ColorEquals(launchSurfaceDisabled.Fill, 255, 0x08, 0x16, 0x1F) ||
            !ColorEquals(launchSurfaceDisabled.Stroke, 255, 0x1D, 0x3A, 0x48))
            throw new InvalidOperationException(
                "The continuous launch outer frames must use the expected normal and disabled HUD colors.");

        async Task<(Controls.HudSegmentFrame Hover, Controls.HudSegmentFrame Pressed,
            ContentPresenter Presenter)> RealizeLaunchSegmentAsync(
            Controls.LaunchSegmentButton button, string label)
        {
            Controls.HudSegmentFrame? hover = null;
            Controls.HudSegmentFrame? pressed = null;
            ContentPresenter? presenter = null;
            if (!await WaitForSmokeConditionAsync(() =>
                {
                    hover = FindVisualDescendantByName<Controls.HudSegmentFrame>(button, "HoverFace");
                    pressed = FindVisualDescendantByName<Controls.HudSegmentFrame>(button, "PressedFace");
                    presenter = FindVisualDescendantByName<ContentPresenter>(button, "SegmentPresenter");
                    return hover is not null && pressed is not null && presenter is not null &&
                           hover.ActualWidth > 0 && hover.ActualHeight > 0;
                }))
                throw new InvalidOperationException($"The {label} launch segment did not realize its active-state fills.");
            if (hover is null || pressed is null || presenter is null)
                throw new InvalidOperationException($"The {label} launch segment has incomplete active-state fills.");

            var origin = hover.TransformToVisual(button).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (FindVisualDescendantByName<Controls.HudSegmentFrame>(button, "NormalFace") is not null ||
                FindVisualDescendantByName<Controls.HudSegmentFrame>(button, "DisabledFace") is not null ||
                Math.Abs(hover.ActualWidth - button.ActualWidth) > 0.5 ||
                Math.Abs(hover.ActualHeight - button.ActualHeight) > 0.5 ||
                Math.Abs(origin.X) > 0.5 || Math.Abs(origin.Y) > 0.5 ||
                !BrushesEqual(hover.Fill, button.HoverBackground) ||
                !BrushesEqual(pressed.Fill, pressedBackground) ||
                hover.OutlinedEdges != Controls.HudSegmentEdges.None ||
                pressed.OutlinedEdges != Controls.HudSegmentEdges.None ||
                hover.StrokeThickness > 0.001 || pressed.StrokeThickness > 0.001 ||
                hover.CutTopLeft != button.CutTopLeft || hover.CutBottomRight != button.CutBottomRight ||
                pressed.CutTopLeft != button.CutTopLeft || pressed.CutBottomRight != button.CutBottomRight)
                throw new InvalidOperationException(
                    $"The {label} launch segment must draw hit-region fills only and leave the continuous outer frame intact.");

            return (hover, pressed, presenter);
        }

        var originalMainEnabled = launchMain.IsEnabled;
        var originalMenuEnabled = launchMenu.IsEnabled;
        try
        {
            // Keep state assertions independent of any in-flight startup check.
            launchMain.IsEnabled = true;
            launchMenu.IsEnabled = true;
            if (!await WaitForSmokeConditionAsync(() =>
                    launchFrame.ActualWidth >= 249.5 && launchFrame.ActualHeight > 53.5 &&
                    Math.Abs(launchMenu.ActualWidth - 46) <= 0.5 &&
                    Math.Abs(launchMain.ActualWidth + launchMenu.ActualWidth + 1 - launchFrame.ActualWidth) <= 1 &&
                    launchMain.ActualHeight > 53.5 && launchMenu.ActualHeight > 53.5 &&
                    Math.Abs(launchSurfaceNormal.ActualWidth - launchFrame.ActualWidth) <= 0.5 &&
                    Math.Abs(launchSurfaceNormal.ActualHeight - launchFrame.ActualHeight) <= 0.5 &&
                    Math.Abs(launchSurfaceDisabled.ActualWidth - launchFrame.ActualWidth) <= 0.5 &&
                    Math.Abs(launchSurfaceDisabled.ActualHeight - launchFrame.ActualHeight) <= 0.5))
                throw new InvalidOperationException(
                    "The split launch button must keep a 203-DIP main region, 1-DIP divider, 46-DIP arrow region and one full-width continuous outer frame at 54 DIP high.");

            var mainFaces = await RealizeLaunchSegmentAsync(launchMain, "main");
            var menuFaces = await RealizeLaunchSegmentAsync(launchMenu, "launch-method");
            if (startRoot.FindName("LaunchDividerNormalFace") is not Grid dividerNormalFace ||
                startRoot.FindName("LaunchDividerDisabledFace") is not Grid dividerDisabledFace ||
                startRoot.FindName("LaunchDividerNormalEdge") is not Border dividerNormalEdge ||
                startRoot.FindName("LaunchDividerDisabledEdge") is not Border dividerDisabledEdge)
                throw new InvalidOperationException(
                    "The launch split button must keep its state-aware inner divider lines.");
            if (startRoot.FindName("LaunchDividerNormalFill") is not null ||
                startRoot.FindName("LaunchDividerDisabledFill") is not null ||
                !BrushesEqual(dividerNormalEdge.Background, accentBorder) ||
                !ColorEquals(dividerDisabledEdge.Background, 255, 0x1D, 0x3A, 0x48) ||
                dividerNormalEdge.Width != 1 || dividerDisabledEdge.Width != 1 ||
                dividerNormalEdge.Margin.Top != 7 || dividerNormalEdge.Margin.Bottom != 7 ||
                dividerDisabledEdge.Margin.Top != 7 || dividerDisabledEdge.Margin.Bottom != 7)
                throw new InvalidOperationException(
                    "The launch divider must be a single state-aware vertical line without duplicating the outer frame fill or borders.");
            var segmentRoot = FindVisualDescendantByName<Grid>(launchMain, "LaunchSegmentRoot");
            if (segmentRoot is null ||
                !VisualStateManager.GetVisualStateGroups(segmentRoot).OfType<VisualStateGroup>()
                    .Where(group => group.Name == "CommonStates")
                    .SelectMany(group => group.Transitions)
                    .Any(transition => transition.GeneratedDuration == TimeSpan.FromMilliseconds(140)))
                throw new InvalidOperationException(
                    "The launch segment state faces must use the 140ms HUD hover transition.");

            if (!await WaitForSmokeConditionAsync(() =>
                    dividerNormalFace.Opacity >= 0.99 && dividerDisabledFace.Opacity <= 0.01 &&
                    launchSurfaceNormal.Opacity >= 0.99 && launchSurfaceDisabled.Opacity <= 0.01))
                throw new InvalidOperationException(
                    "The continuous launch frame and inner divider did not follow the enabled launch segments.");
            if (!VisualStateManager.GoToState(launchMain, "Normal", false) ||
                !VisualStateManager.GoToState(launchMenu, "Normal", false) ||
                !await WaitForSmokeConditionAsync(() =>
                    mainFaces.Hover.Opacity <= 0.01 && mainFaces.Pressed.Opacity <= 0.01 &&
                    menuFaces.Hover.Opacity <= 0.01 && menuFaces.Pressed.Opacity <= 0.01))
                throw new InvalidOperationException("The launch split button did not return to its normal state.");

            var stateChecks = new (Controls.LaunchSegmentButton Button, string Label, Brush ExpectedHoverForeground,
                Controls.HudSegmentFrame OtherHover, Controls.HudSegmentFrame Hover,
                Controls.HudSegmentFrame Pressed, ContentPresenter Presenter)[]
            {
                (launchMain, "launch action", textPrimary, menuFaces.Hover, mainFaces.Hover,
                    mainFaces.Pressed, mainFaces.Presenter),
                (launchMenu, "launch-method arrow", accentHover, mainFaces.Hover, menuFaces.Hover,
                    menuFaces.Pressed, menuFaces.Presenter),
            };
            foreach (var check in stateChecks)
            {
                if (!VisualStateManager.GoToState(check.Button, "Normal", false) ||
                    !await WaitForSmokeConditionAsync(() =>
                        check.Hover.Opacity <= 0.01 && check.Pressed.Opacity <= 0.01 &&
                        BrushesEqual(check.Presenter.Foreground, check.Button.Foreground) &&
                        launchSurfaceNormal.Opacity >= 0.99 && launchSurfaceDisabled.Opacity <= 0.01))
                    throw new InvalidOperationException($"{check.Label} did not restore its normal launch state.");

                if (!VisualStateManager.GoToState(check.Button, "PointerOver", false) ||
                    !await WaitForSmokeConditionAsync(() =>
                        check.Hover.Opacity >= 0.99 && check.Pressed.Opacity <= 0.01 &&
                        check.OtherHover.Opacity <= 0.01 &&
                        launchSurfaceNormal.Opacity >= 0.99 && launchSurfaceDisabled.Opacity <= 0.01 &&
                        BrushesEqual(check.Presenter.Foreground, check.ExpectedHoverForeground)))
                    throw new InvalidOperationException(
                        $"{check.Label} must fill only its own hit region on PointerOver while the shared outer frame stays intact " +
                        $"(hover={check.Hover.Opacity:0.##}, pressed={check.Pressed.Opacity:0.##}, " +
                        $"other={check.OtherHover.Opacity:0.##}, outer={launchSurfaceNormal.Opacity:0.##}, " +
                        $"foreground={check.Presenter.Foreground}, expected={check.ExpectedHoverForeground}).");

                if (!VisualStateManager.GoToState(check.Button, "Pressed", false) ||
                    !await WaitForSmokeConditionAsync(() =>
                        check.Hover.Opacity <= 0.01 && check.Pressed.Opacity >= 0.99 &&
                        launchSurfaceNormal.Opacity >= 0.99))
                    throw new InvalidOperationException($"{check.Label} did not show its distinct pressed fill over the continuous frame.");

                if (!VisualStateManager.GoToState(check.Button, "Disabled", false) ||
                    !await WaitForSmokeConditionAsync(() =>
                        check.Hover.Opacity <= 0.01 && check.Pressed.Opacity <= 0.01 &&
                        BrushesEqual(check.Presenter.Foreground, disabledText)))
                    throw new InvalidOperationException($"{check.Label} did not show its disabled face.");

                if (!VisualStateManager.GoToState(check.Button, "Normal", false) ||
                    !await WaitForSmokeConditionAsync(() =>
                        check.Hover.Opacity <= 0.01 && check.Pressed.Opacity <= 0.01 &&
                        BrushesEqual(check.Presenter.Foreground, check.Button.Foreground)))
                    throw new InvalidOperationException($"{check.Label} did not clear its state faces.");
            }

            launchMain.IsEnabled = false;
            if (!await WaitForSmokeConditionAsync(() =>
                    dividerNormalFace.Opacity <= 0.01 && dividerDisabledFace.Opacity >= 0.99 &&
                    launchSurfaceNormal.Opacity <= 0.01 && launchSurfaceDisabled.Opacity >= 0.99))
                throw new InvalidOperationException(
                    "A disabled launch action must switch the continuous outer frame and divider to their disabled faces.");
            launchMain.IsEnabled = true;
            if (!await WaitForSmokeConditionAsync(() =>
                    dividerNormalFace.Opacity >= 0.99 && dividerDisabledFace.Opacity <= 0.01 &&
                    launchSurfaceNormal.Opacity >= 0.99 && launchSurfaceDisabled.Opacity <= 0.01))
                throw new InvalidOperationException(
                    "The continuous launch frame and divider did not recover from disabled state.");

            launchMenu.IsEnabled = false;
            if (!await WaitForSmokeConditionAsync(() =>
                    menuFaces.Hover.Opacity <= 0.01 && menuFaces.Pressed.Opacity <= 0.01 &&
                    BrushesEqual(menuFaces.Presenter.Foreground, disabledText) &&
                    launchSurfaceNormal.Opacity >= 0.99))
                throw new InvalidOperationException("A disabled launch-method arrow must not keep its hoverable fill or break the shared outer frame.");
            launchMenu.IsEnabled = true;
            if (!await WaitForSmokeConditionAsync(() =>
                    BrushesEqual(menuFaces.Presenter.Foreground, launchMenu.Foreground) &&
                    launchSurfaceNormal.Opacity >= 0.99))
                throw new InvalidOperationException("The launch-method arrow did not recover from disabled state.");
        }
        finally
        {
            launchMain.IsEnabled = originalMainEnabled;
            launchMenu.IsEnabled = originalMenuEnabled;
        }
    }

    private static async Task<bool> WaitForSmokeConditionAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (condition())
                return true;
            if (watch.Elapsed >= SmokeConditionTimeout)
                return false;
            await Task.Delay(SmokeConditionPollMilliseconds);
        }
    }

    private static void WriteSmokeFbmod(
        string path,
        string title,
        string author,
        string category,
        string version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false), leaveOpen: false);
        writer.Write(0x01005954534F5246UL);
        writer.Write(6u);
        writer.Write(0L);
        writer.Write(0);
        WriteSmokeString(writer, "bfv");
        writer.Write(0u);
        foreach (var value in new[]
                 {
                     title, author, category, version, "smoke", string.Empty
                 })
        {
            WriteSmokeString(writer, value);
        }
        writer.Write(Encoding.UTF8.GetBytes("smoke-payload"));
    }

    private static void WriteSmokeBotPluginFixture(string instanceRoot)
    {
        var plugins = Path.Combine(instanceRoot, "plugins");
        var plugin = Path.Combine(plugins, "Tonga-Bots");
        var server = Path.Combine(plugin, "Server");
        Directory.CreateDirectory(server);
        var utf8 = new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(plugins, "modlist.txt"), "Tonga-Bots\n", utf8);
        File.WriteAllText(Path.Combine(plugin, "plugin.json"), "{\"Name\":\"Tonga-Bots\"}\n", utf8);
        File.WriteAllText(Path.Combine(server, "init.lua"),
            "require('LauncherBridge').Install(BotManager)\n", utf8);
        File.WriteAllText(Path.Combine(server, "Behavior.lua"),
            "Behavior.Keys = { \"AttackPressure\", \"BattleAttraction\", \"EngagementDistance\", " +
            "\"FlankingAbility\", \"DefenseCommitment\", \"ObjectiveDiscipline\", \"SquadCohesion\", " +
            "\"Awareness\", \"ReactionSpeed\", \"Marksmanship\", \"CoverDiscipline\", \"ReviveWillingness\", " +
            "\"ResupplyWillingness\", \"EngineeringWillingness\", \"AntiVehicleWillingness\", " +
            "\"VehicleUtilization\", \"RespawnDelay\", \"GiveUpSeconds\", \"SquadSpawnChance\", \"DefaultOrder\" }\n" +
            "function Behavior.Key() end\nfunction Behavior.Parse() end\n" +
            "function Behavior.Set() end\nfunction Behavior.Refresh() end\n" +
            "function Behavior.Value() end\nfunction Behavior.Override() end\n", utf8);
        File.WriteAllText(Path.Combine(server, "LauncherBridge.lua"),
            "local Behavior = require('Behavior')\n" +
            "local requestFile, responseFile = \"tpv-request.txt\", \"tpv-response.txt\"\n" +
            "function snapshot() return \"global.AttackPressure=50\" end\n" +
            "function Bridge.Update() end\nBehavior.Set()\nBehavior.Refresh()\n" +
            "Commands.SaveBehavior() Commands.BeginLauncherSession() respond() global. team\n", utf8);
        File.WriteAllText(Path.Combine(server, "Commands.lua"),
            "function Commands.BeginLauncherSession() end\ntpv-launch-session.txt\n", utf8);
    }

    private static void WriteSmokeString(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.UTF8.GetBytes(value));
        writer.Write((byte)0);
    }

    private static string GetSmokeRootName(string pageId) => pageId switch
    {
        PageIds.MainMenu => "MainMenuPageRoot",
        PageIds.OnlineSetup => "OnlineHostPageRoot",
        PageIds.RoomConsole => "OnlineRoomPageRoot",
        PageIds.OnlineList => "OnlineServersPageRoot",
        PageIds.OnlineRoomDetail => "OnlineRoomDetailPageRoot",
        PageIds.LanSetup => "LanHostPageRoot",
        PageIds.LanRoom => "LanRoomPageRoot",
        PageIds.LanList => "LanBrowsePageRoot",
        PageIds.LanRoomDetail => "LanRoomDetailPageRoot",
        PageIds.Rotation => "RotationPageRoot",
        PageIds.ServerSettings => "ServerSettingsPageRoot",
        PageIds.BotBehavior => "BotBehaviorPageRoot",
        PageIds.Console => "ConsolePageRoot",
        PageIds.Mods => "ModsPageRoot",
        PageIds.ModCatalog => "ModCatalogPageRoot",
        PageIds.AppliedMods => "AppliedModsPageRoot",
        PageIds.LanModList => "LanModListPageRoot",
        _ => string.Empty
    };

    private static T? FindVisualDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                return match;
            if (FindVisualDescendant<T>(child) is { } nested)
                return nested;
        }
        return null;
    }

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                yield return match;
            foreach (var nested in FindVisualDescendants<T>(child))
                yield return nested;
        }
    }

    private static T? FindVisualDescendantByName<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match && match.Name == name)
                return match;
            if (FindVisualDescendantByName<T>(child, name) is { } nested)
                return nested;
        }
        return null;
    }

    private static int ValidateInputTextCentering(DependencyObject root, string scope)
    {
        var validated = 0;
        var numberBoxInputs = new HashSet<TextBox>();
        foreach (var numberBox in FindVisualDescendants<NumberBox>(root))
        {
            if (numberBox.ActualWidth <= 0 || numberBox.ActualHeight <= 0)
                continue;
            var input = FindVisualDescendant<TextBox>(numberBox);
            if (input is null || input.ActualWidth <= 0 || input.ActualHeight <= 0)
                throw new InvalidOperationException(
                    $"UI smoke input alignment failed in {scope}: a NumberBox has no realized inner TextBox.");
            numberBoxInputs.Add(input);
            ValidateTextHostCenter(input, $"{scope} NumberBox");
            validated++;
        }

        foreach (var textBox in FindVisualDescendants<TextBox>(root))
        {
            if (numberBoxInputs.Contains(textBox) || textBox.ActualWidth <= 0 || textBox.ActualHeight <= 0)
                continue;
            var expected = textBox.AcceptsReturn ? VerticalAlignment.Top : VerticalAlignment.Center;
            var kind = textBox.AcceptsReturn ? "multiline TextBox" : "single-line TextBox";
            if (textBox.VerticalContentAlignment != expected)
                throw new InvalidOperationException(
                    $"UI smoke input alignment failed in {scope}: {kind} VerticalContentAlignment is " +
                    $"{textBox.VerticalContentAlignment}, expected {expected} (height={textBox.ActualHeight:0.##}, " +
                    $"font={textBox.FontSize:0.###}, padding={textBox.Padding}).");
            ValidateTextControlParts(textBox, expected, $"{scope} {kind}");
            if (!textBox.AcceptsReturn)
                ValidateTextHostCenter(textBox, $"{scope} {kind}");
            validated++;
        }

        foreach (var passwordBox in FindVisualDescendants<PasswordBox>(root))
        {
            if (passwordBox.ActualWidth <= 0 || passwordBox.ActualHeight <= 0)
                continue;
            if (passwordBox.VerticalContentAlignment != VerticalAlignment.Center)
                throw new InvalidOperationException(
                    $"UI smoke input alignment failed in {scope}: PasswordBox VerticalContentAlignment is " +
                    $"{passwordBox.VerticalContentAlignment}, expected Center.");
            ValidateTextControlParts(passwordBox, VerticalAlignment.Center, $"{scope} PasswordBox");
            ValidateTextHostCenter(passwordBox, $"{scope} PasswordBox");
            validated++;
        }
        return validated;
    }

    private static void ValidateTextControlParts(Control control, VerticalAlignment expected, string scope)
    {
        var content = FindVisualDescendantByName<FrameworkElement>(control, "ContentElement");
        if (content is null || content.VerticalAlignment != expected)
            throw new InvalidOperationException(
                $"UI smoke input alignment failed in {scope}: ContentElement VerticalAlignment is " +
                $"{content?.VerticalAlignment.ToString() ?? "missing"}, expected {expected} " +
                $"(height={control.ActualHeight:0.##}, padding={control.Padding}).");
        var placeholder = FindVisualDescendantByName<FrameworkElement>(control, "PlaceholderTextContentPresenter");
        if (placeholder is null || placeholder.VerticalAlignment != expected)
            throw new InvalidOperationException(
                $"UI smoke input alignment failed in {scope}: placeholder VerticalAlignment is " +
                $"{placeholder?.VerticalAlignment.ToString() ?? "missing"}, expected {expected}.");
    }

    private static void ValidateTextHostCenter(Control control, string scope)
    {
        var presenter = FindVisualDescendantByName<FrameworkElement>(control, "ScrollContentPresenter");
        if (presenter is null || presenter.ActualHeight <= 0)
            throw new InvalidOperationException(
                $"UI smoke input alignment failed in {scope}: the text line host was not realized.");
        var top = presenter.TransformToVisual(control)
            .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        var centerDelta = top + presenter.ActualHeight / 2 - control.ActualHeight / 2;
        // Allow for layout rounding; the assertion is about the text line host
        // being centered, not about a particular pixel or control height.
        var tolerance = Math.Max(1.0, presenter.ActualHeight * 0.1);
        if (Math.Abs(centerDelta) > tolerance)
            throw new InvalidOperationException(
                $"UI smoke input alignment failed in {scope}: text line center is {centerDelta:0.###} DIP " +
                $"from the input center (height={control.ActualHeight:0.##}, lineHeight={presenter.ActualHeight:0.##}, " +
                $"font={control.FontSize:0.###}, padding={control.Padding}).");
    }

    private nint WindowSubclassProc(nint hWnd, uint message, nint wParam, nint lParam, nuint uIdSubclass, nint dwRefData)
    {
        if (message == WmGetMinMaxInfo && lParam != 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                var dpi = GetDpiForWindow(hWnd);
                var scale = Math.Max(1.0, dpi / 96.0);
                info.MinTrackSize.X = (int)Math.Round(MinimumLogicalWidth * scale);
                info.MinTrackSize.Y = (int)Math.Round(MinimumLogicalHeight * scale);
                Marshal.StructureToPtr(info, lParam, false);
            }
            catch
            {
                // Leave the default constraints if the structure cannot be read.
            }
        }
        return DefSubclassProc(hWnd, message, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, nint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(nint hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hWnd, uint uMsg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
