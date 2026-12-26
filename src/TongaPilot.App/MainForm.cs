using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm : Form, ILauncherHost
{
    private static readonly Size ShellClientSize = new(1280, 820);
    private static readonly Size ShellMinimumSize = new(1040, 680);
    private static readonly Padding ShellPadding = new(6);

    private readonly AppPaths _paths = AppPaths.Default;
    private readonly SingleInstanceGuard _instance;
    private readonly string[] _initialArguments;

    private TongaConfig _config;
    private readonly LauncherSettings _settings;
    private LauncherRoomProfile _roomProfile;
    private ServerSettingsProfile _serverSettingsProfile;
    private readonly SemaphoreSlim _hostSettingsOperation = new(1, 1);
    private readonly List<string> _configLoadErrors = new();
    private readonly LauncherLog _log;
    private readonly HttpClient _http;
    private readonly TongaApiClient _api;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _runtimeGate = new(1, 1);
    private readonly DirectoryStatus _directoryStatus = new();
    private readonly HostRoomSession _roomSession = new();
    private readonly JoinedRoomSession _joinedRoom = new();
    private readonly LanJoinedRoomSession _lanJoinedRoom = new();
    private readonly LanRoomSession _lanSession = new();
    private readonly RconRoomRoster _roomRoster = new();
    private readonly AppPageRegistry _pages = new();
    private RuntimeSettingsSnapshot? _runtimeSettings;
    private RuntimeConsoleFeedback? _runtimeConsoleFeedback;

    private bool _initializing = true;
    private bool _closing;
    private Process? _game;
    private RconClient? _rcon;
    private int _controlPort;
    private string? _gamePath;
    private string? _runtimeDllPath;
    private string _gameStatusSource = "游戏: 未运行";
    private object?[] _gameStatusArgs = Array.Empty<object?>();
    private Color _gameStatusColor = UiTheme.TextMuted;
    private string _rconStatusSource = "控制: 未连接";
    private object?[] _rconStatusArgs = Array.Empty<object?>();
    private Color _rconStatusColor = UiTheme.TextMuted;
    private bool _applyingLanguage;
    private bool _switchingPage;
    private bool _shellInitialized;
    private LauncherLoadingThread? _loadingThread;
    private TableLayoutPanel? _shellRoot;
    private Queue<Action>? _shellBuildSteps;
    private System.Windows.Forms.Timer? _shellBuildTimer;
    private TaskCompletionSource<bool>? _shellReadyCompletion;
    private bool _uiSmokeTest;
    private bool _uiSmokeDpiTransition;
    private IReadOnlyList<string> _uiSmokePageIds = Array.Empty<string>();
    private int _appliedDpiRefreshVersion;
    private readonly Queue<TongaLink> _pendingLinks = new();
    private int _botPluginLocalInspectVersion;
    private PagePrewarmer? _prewarmer;
    private System.Windows.Forms.Timer? _featurePageBuildTimer;
    private readonly HashSet<Control> _deferredLanguagePages = new();
    private readonly System.Windows.Forms.Timer _dpiRefreshTimer = new() { Interval = 80 };
    private int _dpiRefreshVersion;
    private bool _dpiRefreshRunning;
    private long _dpiQueuedTimestamp;

    private HudSplitButton _startGameButton = null!;
    private LaunchMethodMenu? _launchMethodMenu;
    private Button _updateBotsButton = null!;
    private bool _botPluginOperationRunning;
    private Button _returnToStartButton = null!;
    private Button _returnToMainButton = null!;
    private Button _backButton = null!;
    private Button _closeRoomTopButton = null!;
    private Button _returnRoomTopButton = null!;
    private Button _openConsoleButton = null!;
    private readonly Stack<LauncherTabPage> _navigationHistory = new();
    private bool _navigatingBack;
    private LauncherTabControl _tabs = null!;
    private LauncherTabPage _startTab = null!;
    private LauncherTabPage? _mainMenuTab;
    private LauncherTabPage _settingsTab = null!;
    private Label _startStatusLabel = null!;
    private Button _startSettingsButton = null!;
    private Button _cancelWaitButton = null!;
    private TableLayoutPanel _startupCleanupSection = null!;
    private Button _cleanupProcessesButton = null!;
    private bool _startupCleanupSuggested;
    private bool _backgroundCleanupRunning;
    private HudComboBox _statusLanguageCombo = null!;
    private bool _featureUiShown;
    private Control _statusStrip = null!;
    private Label _gameStatusLabel = null!;
    private Label _rconStatusLabel = null!;
    private Label _launcherVersionLabel = null!;

    private UiTextBox _bfvPathBox = null!;
    private UiTextBox _dllPathBox = null!;
    private UiTextBox _botPluginRepositoryBox = null!;
    private Label _botPluginRepositoryError = null!;
    private UiTextBox _controlHostBox = null!;
    private UiNumericUpDown _controlPortNumeric = null!;
    private UiNumericUpDown _rconAuthTimeoutNumeric = null!;
    private UiTextBox _rconPasswordBox = null!;
    private CheckBox _showRconPassword = null!;
    private Button _applyRconButton = null!;
    private Button _disconnectButton = null!;
    private Label _configPathLabel = null!;
    private Label _launcherSettingsPathLabel = null!;
    private Label _logPathLabel = null!;
    private Label _roomProfilePathLabel = null!;
    private Label _rulesProfilePathLabel = null!;
    private Button _saveSettingsButton = null!;
    private Button _reloadConfigButton = null!;
    private Button _copyDiagnosticsButton = null!;
    private Button _openDataButton = null!;
    private Button _openLogButton = null!;
    private Button _autoFindBfvButton = null!;
    private Button _browseBfvButton = null!;
    private Button _useDefaultDllButton = null!;
    private Button _browseDllButton = null!;

    private Label _dllHashLabel = null!;

    public MainForm(SingleInstanceGuard instance, string[] arguments)
    {
        _instance = instance;
        _initialArguments = arguments;
        AppIcon.Apply(this);

        DoubleBuffered = true;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw,
            true);

        try
        {
            _config = TongaConfig.Load(_paths);
        }
        catch (Exception ex)
        {
            _config = TongaConfig.CreateEmpty();
            _configLoadErrors.Add(ex.Message);
        }

        _settings = LauncherSettings.Load(_paths.LauncherSettingsPath);
        _settings.Language = LauncherLocalization.NormalizeLanguage(_settings.Language);
        LauncherLocalization.SetLanguage(_settings.Language);
        _gamePath = BfvLocator.NormalizeGamePath(_settings.BfvPath);
        _runtimeDllPath = _paths.FindConfiguredRuntimeDll(
            _settings.TongaDllPath, _settings.TongaDllPathExplicit);
        if (_gamePath is not null)
            _settings.BfvPath = _gamePath;
        if (_runtimeDllPath is not null)
            _settings.TongaDllPath = _runtimeDllPath;

        _log = new LauncherLog(_paths.LauncherLogPath);
        _serverSettingsProfile = LoadServerSettingsProfile();
        _roomProfile = LoadRoomProfile();
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Tonga-Pilot/" + LauncherVersion.Number);
        _api = new TongaApiClient(_http, new Uri(TongaApiClient.DefaultBaseUrl));

        // The real shell is built after the window has been shown. Until then
        // this window stays transparent but visible in the taskbar, so Windows
        // receives a live top-level window and the launcher icon before the
        // expensive UI work. The actual loading window is hosted on its own STA
        // thread (see MainForm_Shown) so shell construction cannot stall it.
        // DPI scaling is enabled once the shell controls exist.
        _initializing = true;
        ConfigureWindow();
        Opacity = 0;

        InitializeBackdropRefresh();
        _dpiRefreshTimer.Tick += OnDpiRefreshTimerTick;
        InitializeRuntimeStatusMonitoring();
        _instance.ArgumentsReceived += OnForwardedArguments;
        _joinedRoom.Changed += (_, _) => UpdateNavigationChrome();
        _lanJoinedRoom.Changed += (_, _) => UpdateNavigationChrome();

        Shown += MainForm_Shown;
        FormClosing += MainForm_FormClosing;
        Activated += (_, _) =>
        {
            if (DeviceDpi == UiFonts.ActiveDpi)
                return;
            UiFonts.SetActiveDpi(DeviceDpi);
            QueueUiDpiRefresh();
        };
        DpiChanged += (_, e) =>
        {
            var dispatchWatch = Stopwatch.StartNew();
            UiFonts.SetActiveDpi(DeviceDpi);
            if (!_shellInitialized)
            {
                // WinForms applies its own WM_DPICHANGED bounds after the
                // DpiChanged event; defer the compact-window metric update so
                // it wins over that transient suggestion.
                if (IsHandleCreated && !IsDisposed)
                {
                    try { BeginInvoke(new Action(ApplyLoadingWindowMetrics)); }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                }
                return;
            }

            QueueUiDpiRefresh();
            if (_uiSmokeDpiTransition && IsHandleCreated && !IsDisposed)
            {
                try
                {
                    BeginInvoke(new Action(() =>
                        _log.Info(
                            $"UI DPI smoke dispatch returned after {dispatchWatch.ElapsedMilliseconds} ms.")));
                }
                catch (InvalidOperationException) { }
            }
        };
    }

    /// <summary>
    /// Coalesces the burst of WM_DPICHANGED messages during a cross-monitor
    /// drag. The actual refresh runs on the UI thread after the window has
    /// settled, and only refreshes the visible shell plus the selected page.
    /// </summary>
    private void QueueUiDpiRefresh()
    {
        _dpiRefreshVersion++;
        if (_uiSmokeDpiTransition)
        {
            _log.Info(
                $"UI DPI smoke queue: version={_dpiRefreshVersion}, DeviceDpi={DeviceDpi}, " +
                $"active={UiFonts.ActiveDpi}, running={_dpiRefreshRunning}, initialized={_shellInitialized}.");
        }
        if (_closing || IsDisposed || !_shellInitialized || _dpiRefreshRunning)
            return;

        _dpiRefreshTimer.Stop();
        _dpiQueuedTimestamp = Stopwatch.GetTimestamp();
        _dpiRefreshTimer.Start();
    }

    private void OnDpiRefreshTimerTick(object? sender, EventArgs e)
    {
        _dpiRefreshTimer.Stop();
        var queuedForMs = _dpiQueuedTimestamp == 0
            ? 0
            : (long)Stopwatch.GetElapsedTime(_dpiQueuedTimestamp).TotalMilliseconds;
        if (_uiSmokeDpiTransition)
        {
            _log.Info(
                $"UI DPI smoke tick: version={_dpiRefreshVersion}, DeviceDpi={DeviceDpi}, " +
                $"active={UiFonts.ActiveDpi}, running={_dpiRefreshRunning}, queuedFor={queuedForMs} ms.");
        }
        if (_closing || IsDisposed || !_shellInitialized || _dpiRefreshRunning)
            return;

        var version = _dpiRefreshVersion;
        _dpiRefreshRunning = true;
        try
        {
            ApplyDeferredUiDpiRefresh();
        }
        catch (Exception ex)
        {
            _log.Warn("Deferred UI DPI refresh failed: " + ex.Message);
        }
        finally
        {
            _dpiRefreshRunning = false;
        }

        if (_dpiRefreshVersion != version || DeviceDpi != UiFonts.ActiveDpi)
            QueueUiDpiRefresh();
    }

    private void ApplyDeferredUiDpiRefresh()
    {
        if (_closing || IsDisposed || !_shellInitialized)
            return;

        var stopwatch = Stopwatch.StartNew();
        var dpi = DeviceDpi;
        UiFonts.SetActiveDpi(dpi);

        // Do not walk the whole Form: hidden LauncherTabPages are still in the
        // control tree and may contain thousands of controls after unlock.
        // The selected page and the persistent chrome are refreshed now.
        if (_header is { IsDisposed: false })
            UiFonts.ApplyToTree(_header);
        if (_statusStrip is { IsDisposed: false })
            UiFonts.ApplyToTree(_statusStrip);
        if (_tabs?.SelectedTab is { IsDisposed: false } selected)
        {
            UiFonts.ApplyToTree(selected);
            _pages.RefreshDpiIfNeeded(selected, dpi);
        }

        UpdateMaximizedBounds();
        _prewarmer?.InvalidateForDpi();
        InvalidateVisibleShell();
        ScheduleUiCacheWarm();
        _log.Info(
            $"Deferred UI DPI refresh: DeviceDpi={dpi}, ClientSize={ClientSize}, " +
            $"elapsed={stopwatch.ElapsedMilliseconds} ms.");
        _appliedDpiRefreshVersion = _dpiRefreshVersion;
    }

    private void InvalidateVisibleShell()
    {
        if (_header is { IsDisposed: false })
            _header.Invalidate(true);
        if (_statusStrip is { IsDisposed: false })
            _statusStrip.Invalidate(true);
        if (_tabs?.SelectedTab is { IsDisposed: false } selected)
            selected.Invalidate(true);
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiFonts.SetActiveDpi(DeviceDpi);
        UiFonts.ApplyToTree(this);
        if (!_shellInitialized)
            ApplyLoadingWindowMetrics();
    }

    private float GetLoadingUiScale()
    {
        var scale = LauncherLoadingView.GetUiScale(DeviceDpi);
        return LauncherLoadingView.ClampToWorkingArea(
            scale,
            Screen.FromHandle(Handle).WorkingArea.Size);
    }

    private void ApplyLoadingWindowMetrics()
    {
        if (_shellInitialized || _closing || IsDisposed)
            return;

        MinimumSize = Size.Empty;
        Padding = Padding.Empty;
        ClientSize = LauncherLoadingView.GetWindowSize(GetLoadingUiScale());
        if (Visible)
            CenterToScreen();
    }

    /// <summary>
    /// Creates only the lightweight window frame used while the real shell is
    /// being built. DPI scaling is intentionally deferred until the controls
    /// exist: AutoScaleMode.None keeps the 96-DPI layout valid while the tree
    /// is constructed, then InitializeShell applies the normal per-monitor
    /// auto-scale once to the whole form and its children.
    /// </summary>
    private void ConfigureWindow()
    {
        Text = Loc.T("Tonga-Pilot - 独立启动器");
        FormBorderStyle = FormBorderStyle.None;
        Padding = Padding.Empty;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = LauncherLoadingView.DesignSize;
        MinimumSize = Size.Empty;
        BackColor = LauncherBackdrop.FallbackColor;
        Font = UiTheme.BodyFont;
    }

    /// <summary>
    /// Builds the visible shell in small UI-thread steps. The shell root stays
    /// detached from the window until every control exists. Splitting the work
    /// keeps the main UI thread responsive; the loading window runs on its own
    /// STA thread and is never blocked by these steps.
    /// </summary>
    private void PrepareShellBuildSteps()
    {
        _shellBuildSteps = new Queue<Action>();
        _shellBuildSteps.Enqueue(BuildShellRoot);
        _shellBuildSteps.Enqueue(BuildShellTitleBar);
        _shellBuildSteps.Enqueue(BuildShellSettingsTab);
        _shellBuildSteps.Enqueue(BuildShellStartTab);
        _shellBuildSteps.Enqueue(BuildShellPages);
        _shellBuildSteps.Enqueue(BuildShellTabs);
        _shellBuildSteps.Enqueue(BuildShellStatusStrip);
        _shellBuildSteps.Enqueue(FinalizeShellContent);
        _shellBuildSteps.Enqueue(CompleteShellBuild);
    }

    private void BuildShellRoot()
    {
        _shellRoot = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent
        };
        _shellRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _shellRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _shellRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _shellRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    }

    private void BuildShellTitleBar()
    {
        // Row 0 is the transparent HUD command rail (no brand/title bar).
        _shellRoot!.Controls.Add(BuildTitleBar(), 0, 0);
    }

    private void BuildShellSettingsTab()
    {
        _settingsTab = BuildSettingsTab();
    }

    private void BuildShellStartTab()
    {
        _startTab = BuildStartTab();
    }

    private void BuildShellPages()
    {
        foreach (var page in PageCatalog.CreateShellPages(this))
        {
            _pages.Add(page);
            UiTheme.ApplyToPage(page.View);
            UiTheme.WrapContentInCard(page.View);
        }
        foreach (var factory in PageCatalog.CreateFeatureFactories(this))
            _pages.AddDeferred(factory);
    }

    private void BuildShellTabs()
    {
        _tabs = new LauncherTabControl
        {
            Dock = DockStyle.Fill,
            ShowTabStrip = false
        };
        UiTheme.ApplyToPage(_settingsTab);
        UiTheme.WrapContentInCard(_settingsTab);
        UiTheme.ApplyToPage(_startTab);
        _tabs.TabPages.Add(_startTab);
        _tabs.TabPages.Add(_settingsTab);
        // Non-feature pages (such as player help) stay available while the
        // RCON-gated feature pages are locked and return with every language.
        foreach (var page in _pages.Pages)
        {
            if (!page.IsFeaturePage)
                _tabs.TabPages.Add(page.View);
        }
        _tabs.SelectedTab = _startTab;
        _tabs.SelectedIndexChanged += (_, _) => OnSelectedPageChanged();
        _shellRoot!.Controls.Add(_tabs, 0, 1);
    }

    private void BuildShellStatusStrip()
    {
        _shellRoot!.Controls.Add(BuildStatusStrip(), 0, 2);
    }

    private void FinalizeShellContent()
    {
        var root = _shellRoot!;

        // Localize the visible shell now. Feature pages are localized when
        // they are built later, using the language active at that time.
        UiLocalization.Apply(_startTab);
        UiLocalization.Apply(_settingsTab);
        foreach (var page in _pages.Pages)
            UiLocalization.Apply(page.View);
        UiLocalization.Apply(_header);
        UiLocalization.Apply(_actionBar);
        UiLocalization.Apply(_statusStrip);
        Text = Loc.T("Tonga-Pilot - 独立启动器");
        RefreshWindowButtonAccessibility();
        RefreshWindowChromeState();
        UpdateNavigationChrome();

        // 逐个控件的双缓冲替代 WS_EX_COMPOSITED 整窗离屏合成：后者的
        // 整窗重合成在拉伸和透明控件较多时开销明显，关闭后配合每个控件的
        // 双缓冲可以同时降低帧耗时并避免逐控件中间帧。
        UiTheme.EnableDoubleBuffering(root);
        _prewarmer = new PagePrewarmer(_tabs, _log, page => _pages.PrewarmView(page));
    }

    /// <summary>
    /// Finishes one RCON-gated page. This is the same preparation the shell
    /// used to apply to every page at startup, now applied only when the page
    /// is actually created during the launch wait or before unlock.
    /// </summary>
    private void CompleteFeaturePage(AppPage page)
    {
        UiFonts.SetActiveDpi(DeviceDpi);
        UiTheme.ApplyToPage(page.View);
        UiTheme.WrapContentInCard(page.View);
        UiLocalization.Apply(page.View);
        page.BindFromSettings();
        if (string.Equals(page.Id, PageIds.MainMenu, StringComparison.Ordinal))
            _mainMenuTab = page.View;
    }

    /// <summary>
    /// Starts building the RCON-gated feature pages one at a time after the
    /// user clicks "Start Game". Construction stays on the UI thread (WinForms
    /// controls are thread-affine) but the timer yields between pages so the
    /// launch wait remains responsive.
    /// </summary>
    private void StartFeaturePageBuild()
    {
        if (_closing || IsDisposed || !_pages.HasDeferredPages || _featurePageBuildTimer is not null)
            return;

        var timer = new System.Windows.Forms.Timer { Interval = 30 };
        timer.Tick += (_, _) => BuildNextFeaturePage();
        _featurePageBuildTimer = timer;
        timer.Start();
    }

    private void BuildNextFeaturePage()
    {
        if (_closing || IsDisposed)
        {
            StopFeaturePageBuild();
            return;
        }

        var page = AddNextDeferredFeaturePage();
        if (page is not null)
            CompleteFeaturePage(page);
        if (!_pages.HasDeferredPages)
            StopFeaturePageBuild();
    }

    /// <summary>
    /// Creates every remaining feature page synchronously. Used before the
    /// feature UI unlocks (or when a startup link needs the online handler),
    /// so the RCON gate never exposes an incomplete page set.
    /// </summary>
    private void EnsureFeaturePagesBuilt()
    {
        StopFeaturePageBuild();
        while (AddNextDeferredFeaturePage() is { } page)
            CompleteFeaturePage(page);
        _mainMenuTab ??= _pages.Find(PageIds.MainMenu)?.View;
    }

    /// <summary>
    /// A dialog opened on another DPI monitor can temporarily change the
    /// thread's active font set. Page construction must always use the main
    /// window's current DPI so its initial bounds and fonts agree.
    /// </summary>
    private AppPage? AddNextDeferredFeaturePage()
    {
        UiFonts.SetActiveDpi(DeviceDpi);
        return _pages.AddNextDeferred();
    }

    private void StopFeaturePageBuild()
    {
        var timer = _featurePageBuildTimer;
        _featurePageBuildTimer = null;
        if (timer is null)
            return;

        timer.Stop();
        timer.Dispose();
    }

    private void ShowFeaturePage(string pageId)
    {
        if (_tabs is null)
            return;
        if (string.Equals(pageId, PageIds.Settings, StringComparison.Ordinal))
        {
            ShowSettingsPage();
            return;
        }

        var page = _pages.Find(pageId);
        if (page is null || !_tabs.TabPages.Contains(page.View))
            return;
        // Help and settings are shell utilities; only gameplay pages stay
        // behind the local RCON gate.
        if (page.IsFeaturePage && !_featureUiShown)
            return;

        if (!page.CanEnter(out var blockedReason))
        {
            _log.Warn($"Navigation to '{pageId}' blocked: {blockedReason ?? "state validation failed"}.");
            if (!string.IsNullOrWhiteSpace(blockedReason))
            {
                UiMessageBox.Show(this, blockedReason, page.View.Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        SelectTab(page.View);
    }

    private void ShowSettingsPage()
    {
        if (_tabs is not null && _tabs.TabPages.Contains(_settingsTab))
            SelectTab(_settingsTab);
    }

    /// <summary>
    /// Switches pages in one layout batch. Visibility and navigation chrome run
    /// while the page is layout-suspended; activation runs only after the batch
    /// is laid out, so OnActivated can show/hide or retitle controls and let
    /// WinForms lay them out normally. Activating while the whole tree was
    /// suspended dropped those nested layout requests and left pages such as
    /// the online room console stuck at their previous empty-state size.
    /// </summary>
    private void SelectTab(LauncherTabPage page)
    {
        if (_tabs is null || page is null || ReferenceEquals(_tabs.SelectedTab, page))
            return;
        if (!_tabs.TabPages.Contains(page))
            return;

        // Record the page being left before the selection change so the
        // navigation chrome evaluates the new page against its real history.
        // Returning to the main menu or the start page restarts navigation.
        var previous = _tabs.SelectedTab;
        if (ReferenceEquals(page, _mainMenuTab) || ReferenceEquals(page, _startTab))
            _navigationHistory.Clear();
        else if (!_navigatingBack && previous is not null)
            _navigationHistory.Push(previous);

        // Finish hidden handle/layout/cache warm-up before the new page becomes
        // visible. The old page stays on screen while any remaining cache is
        // built, instead of showing a partly painted new page.
        PreparePageForDisplay(page);
        _prewarmer?.WarmNow(page);
        BeginAtomicUiFrame();
        _switchingPage = true;
        var selected = false;
        SuspendLayout();
        _tabs.SuspendLayout();
        UiLocalization.SuspendLayoutTree(page);
        try
        {
            _tabs.SelectedTab = page;
            selected = ReferenceEquals(_tabs.SelectedTab, page);
        }
        finally
        {
            UiLocalization.ResumeLayoutTree(page, false);
            _tabs.ResumeLayout(false);
            ResumeLayout(false);
            _switchingPage = false;

            // Deferred language layout must run after ResumeLayout: WinForms
            // does not complete nested layout while a container is suspended.
            if (_deferredLanguagePages.Remove(page))
                UiLocalization.PerformLayoutTree(page);

            page.PerformLayout();
            _tabs.PerformLayout();
            PerformLayout();

            if (selected)
            {
                _pages.NotifySelectedView(page);
            }
        }

        if (selected)
            QueuePageFontRefreshAfterDisplay(page);
    }

    /// <summary>
    /// A hidden page can lack child handles during WM_DPICHANGED. WinForms has
    /// already scaled its managed bounds then, but the first handle creation can
    /// deliver the child DPI notification a second time and rescale its pixel
    /// fonts again. Re-apply the canonical active font set once after the page
    /// has been displayed and the queued DPI messages have drained.
    /// </summary>
    private void QueuePageFontRefreshAfterDisplay(LauncherTabPage page)
    {
        if (_closing || IsDisposed)
            return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (_closing || IsDisposed || page.IsDisposed ||
                    !ReferenceEquals(_tabs.SelectedTab, page) ||
                    page.DeviceDpi != UiFonts.ActiveDpi)
                {
                    return;
                }

                UiFonts.ApplyToTree(page);
                page.PerformLayout();
                page.Invalidate(true);
            }));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>
    /// Applies the current monitor font set and page-specific DPI layout just
    /// before a page becomes visible. Hidden pages therefore do not pay for a
    /// DPI move made while another page is on screen.
    /// </summary>
    private void PreparePageForDisplay(LauncherTabPage page)
    {
        if (page is null || page.IsDisposed)
            return;

        UiFonts.ApplyToTree(page);
        _pages.RefreshDpiIfNeeded(page, UiFonts.ActiveDpi);
    }

    /// <summary>
    /// Queues the hidden pages that are currently in the tab container for
    /// idle warm-up. Called after the window is shown, after the feature pages
    /// are unlocked, and after a DPI or settled window-size change.
    /// </summary>
    private void SchedulePagePrewarm()
    {
        if (_prewarmer is null || _tabs is null || _closing || IsDisposed)
            return;

        var pages = new List<LauncherTabPage>(_tabs.TabCount);
        for (var i = 0; i < _tabs.TabCount; i++)
        {
            if (_tabs.PageAt(i) is { } page)
                pages.Add(page);
        }

        _prewarmer.Start(pages);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // 全局背景覆盖整个窗口客户区；透明子控件会逐级回到这里。优先使用
        // Graphics 的实际可见区域（透明父级传来的 ClipRectangle 往往是整窗），
        // 避免为一个小控件重绘整张背景。
        var clip = e.ClipRectangle;
        try
        {
            var visible = e.Graphics.VisibleClipBounds;
            if (visible.Width > 0 && visible.Height > 0 &&
                visible.Width < 1_000_000 && visible.Height < 1_000_000)
            {
                clip = Rectangle.Intersect(clip, Rectangle.Ceiling(visible));
            }
        }
        catch
        {
            // 极端情况下退回 PaintEventArgs 提供的脏区。
        }

        LauncherBackdrop.Paint(e.Graphics, ClientSize, clip);
    }

    private Control BuildStatusStrip()
    {
        // 使用可透明的 Label 替代原生 StatusStrip，避免底部出现不透明灰条。
        var strip = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 7,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(12, 4, 12, 5),
            Margin = new Padding(0)
        };
        strip.Paint += (_, e) =>
        {
            using var line = new Pen(Color.FromArgb(92, UiTheme.CardBorder), 1f);
            using var accent = new Pen(UiTheme.Accent, 1f);
            e.Graphics.DrawLine(line, 10, 0, strip.ClientSize.Width - 10, 0);
            e.Graphics.DrawLine(accent, 10, 0, 74, 0);
            if (strip.ClientSize.Width > 92)
                e.Graphics.DrawLine(accent, 82, 0, 88, 0);
        };
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _gameStatusLabel = MakeStatusLabel("游戏: 未运行", UiTheme.TextMuted);
        _rconStatusLabel = MakeStatusLabel("控制: 未连接", UiTheme.TextMuted);
        _launcherVersionLabel = MakeStatusLabel(
            Loc.F("启动器版本: {0}", LauncherVersion.Display),
            UiTheme.TextSecondary);

        var versionFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };
        versionFlow.Controls.Add(_launcherVersionLabel);
        var githubLink = new GitHubLink { Margin = new Padding(6, 0, 0, 0) };
        githubLink.RepositoryClicked += (_, _) => OpenGitHubRepository();
        versionFlow.Controls.Add(githubLink);
        UiTheme.CenterFlowChildren(versionFlow);
        UiTheme.ApplyToPage(versionFlow);

        // 帮助和语言选择固定在状态栏右侧，帮助位于语言左侧。使用单行
        // TableLayoutPanel 并让每个子控件按垂直居中锚定，避免 FlowLayoutPanel
        // 的自动边距把短文本推到组合框上方。
        var languageGroup = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        languageGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        languageGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        languageGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        languageGroup.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var helpLink = new LinkLabel
        {
            Text = "帮助",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextSecondary,
            LinkColor = UiTheme.Accent,
            ActiveLinkColor = UiTheme.AccentHover,
            VisitedLinkColor = UiTheme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Font = UiTheme.MonoFont,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
            TabStop = true,
            Margin = new Padding(0, 0, 14, 0)
        };
        helpLink.LinkClicked += (_, _) => ShowFeaturePage(PageIds.Help);
        UiTheme.CenterRowControl(helpLink, stretchWidth: false);
        languageGroup.Controls.Add(helpLink, 0, 0);
        var languageLabel = new Label
        {
            Text = "语言",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.MonoFont,
            Margin = new Padding(0, 0, 8, 0)
        };
        UiTheme.CenterRowControl(languageLabel, stretchWidth: false);
        languageGroup.Controls.Add(languageLabel, 1, 0);
        _statusLanguageCombo = new HudComboBox
        {
            Width = 140,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = UiTheme.MonoFont,
            Margin = new Padding(0, 0, 0, 0)
        };
        foreach (var option in LauncherLocalization.SupportedLanguages)
            _statusLanguageCombo.Items.Add(option);
        _statusLanguageCombo.SelectedIndexChanged += (_, _) => OnLanguageSelectionChanged(_statusLanguageCombo);
        UiTheme.CenterRowControl(_statusLanguageCombo, stretchWidth: false);
        languageGroup.Controls.Add(_statusLanguageCombo, 2, 0);
        UiTheme.ApplyToPage(languageGroup);

        strip.Controls.Add(_gameStatusLabel, 0, 0);
        strip.Controls.Add(MakeStatusSeparator(), 1, 0);
        strip.Controls.Add(_rconStatusLabel, 2, 0);
        strip.Controls.Add(MakeStatusSeparator(), 3, 0);
        strip.Controls.Add(versionFlow, 4, 0);
        strip.Controls.Add(languageGroup, 6, 0);
        _statusStrip = strip;
        return strip;
    }

    private static Label MakeStatusLabel(string text, Color color)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = color,
            Font = UiTheme.MonoFont,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };
    }

    private static Label MakeStatusSeparator()
    {
        return new Label
        {
            Text = "│",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Separator,
            Font = UiTheme.MonoFont,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(8, 0, 8, 0)
        };
    }

    /// <summary>
    /// Enables the automatic UI smoke flow. The flow waits for the real shell
    /// (no fixed startup timer), shows the requested shell pages in order and
    /// closes. The default sequence covers the start, settings and help pages.
    /// </summary>
    internal void EnableUiSmokeTest(string[] arguments)
    {
        _uiSmokeTest = true;
        _uiSmokeDpiTransition = Array.Exists(
            arguments,
            argument => string.Equals(
                argument,
                "--ui-smoke-dpi-transition",
                StringComparison.OrdinalIgnoreCase));
        var ids = new List<string>();
        foreach (var argument in arguments)
        {
            if (!argument.StartsWith("--ui-smoke-page=", StringComparison.OrdinalIgnoreCase))
                continue;
            ids.AddRange(argument["--ui-smoke-page=".Length..].Split(
                ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        _uiSmokePageIds = ids;
    }

    private IReadOnlyList<LauncherTabPage> ResolveUiSmokePages()
    {
        if (_uiSmokePageIds.Count == 0)
        {
            return new[]
            {
                _startTab,
                _settingsTab,
                _pages.Find(PageIds.Help)?.View
                    ?? throw new InvalidOperationException("The help page is not available.")
            };
        }

        var pages = new List<LauncherTabPage>(_uiSmokePageIds.Count);
        foreach (var id in _uiSmokePageIds)
        {
            LauncherTabPage? page = id.ToLowerInvariant() switch
            {
                "start" => _startTab,
                PageIds.Settings => _settingsTab,
                PageIds.Help => _pages.Find(PageIds.Help)?.View,
                _ => null
            };
            pages.Add(page ?? throw new InvalidOperationException(
                $"Unknown UI smoke page '{id}'. Use start, settings or help."));
        }
        return pages;
    }

    private async Task RunUiSmokeSequenceAsync()
    {
        try
        {
            VerifyBotPluginStatusCardCaptions();
            VerifyLauncherUpdateCardCacheState();
            VerifyLauncherUpdateCardStableCheckLayout();
            await VerifyLanHostAdapterStatusAsync();
            VerifyRoomControlActions();
            VerifyModeMapSelection();
            VerifyLanRoomDetailPage();
            VerifyServerListColumnLayout();
            VerifyOnlineServersToolbar();
            VerifyDeferredDpiRefreshKeepsHiddenTabsLazy();
            var pages = ResolveUiSmokePages();
            _log.Info($"UI smoke test: checking {pages.Count} shell page(s).");
            foreach (var page in pages)
            {
                SelectTab(page);
                if (!ReferenceEquals(_tabs.SelectedTab, page))
                    throw new InvalidOperationException($"UI smoke test could not select page '{page.Text}'.");

                Invalidate();
                Update();
                await Task.Delay(150);
            }
            _log.Info("UI smoke test: shell pages checked.");
            if (_uiSmokeDpiTransition)
                await RunUiDpiTransitionSmokeAsync();
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            _log.Warn("UI smoke test failed: " + ex);
        }
        finally
        {
            if (!IsDisposed)
                Close();
        }
    }

    private static void VerifyModeMapSelection()
    {
        var language = LauncherLocalization.CurrentLanguage;
        try
        {
            foreach (var code in new[] { LauncherLocalization.SimplifiedChinese, LauncherLocalization.English })
            {
                LauncherLocalization.SetLanguage(code);
                VerifyModeMapLayout();
            }
        }
        finally
        {
            LauncherLocalization.SetLanguage(language);
        }
    }

    private static void VerifyModeMapLayout()
    {
        var selector = new ModeMapSelector();
        using var panel = selector.ModeControl;
        using var maps = selector.MapControl;
        var groups = (HudComboBox)panel.GetControlFromPosition(0, 0)!;
        var variants = (HudComboBox)panel.GetControlFromPosition(1, 0)!;
        panel.AutoSize = false;
        panel.Font = UiTheme.BodyFont;
        panel.Size = new Size(396 * panel.DeviceDpi / 96, 48 * panel.DeviceDpi / 96);
        selector.Select("DakarSolo0", "MP_Arras");
        if (selector.Mode != "DakarSolo0" || selector.Map != "Dakar/Levels/DK_Norway/DK_Norway")
            throw new InvalidOperationException("Restoring Firestorm must preserve the selected team size.");

        for (var i = 0; i < BattlefieldModeCatalog.Groups.Count; i++)
        {
            groups.SelectedIndex = i;
            var modes = BattlefieldModeCatalog.Groups[i].Modes;
            if (variants.Items.Count != modes.Count || variants.Visible != (modes.Count > 1))
                throw new InvalidOperationException("Incorrect room mode variants.");
            panel.PerformLayout();
            if (groups.Width < groups.RequiredItemWidth() ||
                (variants.Visible && (groups.Top != variants.Top || groups.Right >= variants.Left ||
                    variants.Width < variants.RequiredItemWidth() || variants.Right > panel.Width)) ||
                (!variants.Visible && groups.Right + groups.Margin.Right != panel.Width))
                throw new InvalidOperationException($"Incorrect mode layout for {modes[0].ModeId}.");
            for (var j = 0; j < modes.Count; j++)
            {
                variants.SelectedIndex = j;
                var expected = BattlefieldModeCatalog.MapsForMode(modes[j].ModeId);
                if (selector.Mode != modes[j].ModeId || !BattlefieldModeCatalog.IsCompatible(selector.Map, selector.Mode) ||
                    !maps.Items.Cast<MapChoiceItem>().Select(item => item.Value).SequenceEqual(expected.Select(m => m.LevelPath)))
                    throw new InvalidOperationException($"Incorrect map choices for {modes[j].ModeId}.");
            }
        }
    }

    private static void VerifyBotPluginStatusCardCaptions()
    {
        using var card = new BotPluginStatusCard();
        card.RefreshLanguage();
        if (card.LocalCaption != Loc.T("本地"))
            throw new InvalidOperationException("Bot plugin card must label its local installed version.");
        card.SetLocalState(BotPluginLocalState.NotInstalled);
        if (card.LocalValueText != Loc.T("未安装"))
            throw new InvalidOperationException("Bot plugin card must show an uninstalled local state.");
        card.SetLatest(new string('b', 40));
        if (card.CheckActionCaption != Loc.T("检查更新"))
            throw new InvalidOperationException("Bot plugin card must offer an update check before a result is known.");
        card.SetPrimaryAction(BotPluginCardAction.Install);
        if (card.CheckActionCaption != Loc.T("一键安装") || card.ShowsLatestUpdateArrow ||
            card.LatestValueColor != UiTheme.TextPrimary)
            throw new InvalidOperationException(
                "Bot plugin card must offer one-click installation after checking while no plugin is installed.");
        card.SetLocalState(BotPluginLocalState.Installed, new string('a', 40));
        if (card.LocalValueText != "aaaaaaaa")
            throw new InvalidOperationException("Bot plugin card must show the installed local commit.");
        card.SetPrimaryAction(BotPluginCardAction.Update);
        if (card.CheckActionCaption != Loc.T("一键更新") || !card.ShowsLatestUpdateArrow ||
            card.LatestValueColor != UiTheme.Success)
            throw new InvalidOperationException(
                "Bot plugin card must offer the highlighted one-click update state when an update is available.");
        using (var bitmap = new Bitmap(720, 280))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var height = card.MeasureCanvas(600f, 1f);
            card.LayoutCanvas(new RectangleF(0f, 0f, 600f, height), 1f);
            card.DrawCanvas(graphics, StartPageAction.BotCheck, null, null);
        }
        card.SetCheckBusy(true);
        if (card.CheckActionCaption != Loc.T("检查中…"))
            throw new InvalidOperationException("Bot plugin card must show its checking state.");
        card.SetCheckBusy(false);
        card.SetPrimaryAction(BotPluginCardAction.Check);
        if (card.CheckActionCaption != Loc.T("检查更新") || card.ShowsLatestUpdateArrow ||
            card.LatestValueColor != UiTheme.TextPrimary)
            throw new InvalidOperationException("Bot plugin card did not restore its check action.");
        card.SetLocalState(BotPluginLocalState.NotInstalled);
        if (card.LocalValueText != Loc.T("未安装"))
            throw new InvalidOperationException("Bot plugin card must show an uninstalled local state.");
    }

    private void BindUiFromSources()
    {
        _bfvPathBox.Text = _gamePath ?? _settings.BfvPath;
        _dllPathBox.Text = _runtimeDllPath ?? _settings.TongaDllPath;
        _controlHostBox.Text = string.IsNullOrWhiteSpace(_settings.ControlHost) ? "127.0.0.1" : _settings.ControlHost;
        _controlPortNumeric.Value = Math.Clamp(_settings.ControlPort, (int)_controlPortNumeric.Minimum, (int)_controlPortNumeric.Maximum);
        _rconAuthTimeoutNumeric.Value = Math.Clamp(_settings.RconAuthTimeoutSeconds,
            (int)_rconAuthTimeoutNumeric.Minimum, (int)_rconAuthTimeoutNumeric.Maximum);
        _rconPasswordBox.Text = _config.RconPassword;

        _pages.BindFromSettings();
        BindSettingsUi();
        UpdateStatusLabels();
    }

    /// <summary>
    /// Builds the visible shell while the transparent main window is already
    /// shown as the taskbar entry. Construction is split across UI-thread timer
    /// steps so the main window stays responsive; the loading animation runs on
    /// a separate STA thread and is independent of these steps. The completed
    /// shell is scaled to the final window size exactly once.
    /// </summary>
    private async Task<bool> InitializeShellAsync()
    {
        if (_shellInitialized)
            return true;
        if (_closing || IsDisposed)
            return false;

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _shellReadyCompletion = completion;
        _initializing = true;
        try
        {
            PrepareShellBuildSteps();
            var timer = new System.Windows.Forms.Timer { Interval = 25 };
            timer.Tick += OnShellBuildTick;
            _shellBuildTimer = timer;
            timer.Start();
        }
        catch (Exception ex)
        {
            FailShellBuild(ex);
        }

        return await completion.Task;
    }

    private void OnShellBuildTick(object? sender, EventArgs e)
    {
        if (_closing || IsDisposed)
        {
            CancelShellBuild();
            return;
        }

        if (_shellBuildSteps is null || _shellBuildSteps.Count == 0)
        {
            StopShellBuildTimer();
            return;
        }

        var step = _shellBuildSteps.Dequeue();
        try
        {
            step();
        }
        catch (Exception ex)
        {
            FailShellBuild(ex);
            return;
        }

        if (_shellBuildSteps.Count == 0)
            StopShellBuildTimer();
    }

    private void CompleteShellBuild()
    {
        if (_closing || IsDisposed || _shellInitialized)
            return;

        var root = _shellRoot
            ?? throw new InvalidOperationException("The shell root has not been built.");

        _initializing = true;
        try
        {
            // The main window is transparent while the independent loading
            // window keeps animating on its own STA thread. Prepare the
            // completed shell at its 96-DPI design size, lay it out once, and
            // then apply the normal per-monitor DPI scaling.
            SuspendLayout();
            MinimumSize = ShellMinimumSize;
            Padding = ShellPadding;
            ClientSize = ShellClientSize;
            Controls.Add(root);
            ResumeLayout(true);
            PerformLayout();

            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            PerformAutoScale();
            ResumeLayout(true);
            UiFonts.SetActiveDpi(DeviceDpi);
            UiFonts.ApplyToTree(this);
            PerformLayout();
            if (WindowState == FormWindowState.Normal)
                CenterToScreen();

            BindUiFromSources();
        }
        finally
        {
            // Paint the completed shell into the still-invisible main window,
            // then reveal it and close the independent loading window. This
            // also runs if finalization fails so the user never gets stuck with
            // only a transparent main window.
            Invalidate();
            Update();
            Opacity = 1;
            CloseLoadingWindow();
            _initializing = false;
        }

        _shellInitialized = true;
        StartRuntimeStatusWatchdog();
        _log.Info($"Shell ready after {Program.StartupWatch.ElapsedMilliseconds} ms.");

        // Heavy disk/network work starts only after the shell is on screen and
        // pumping messages. UI smoke only needs the shell and its pages, so it
        // skips the game/plugin scans and the network update check.
        if (!_uiSmokeTest)
        {
            _ = DiscoverGamePathAsync();
            RefreshBotPluginLocalState();
        }
        RequestBackdropRefresh();

        var completion = _shellReadyCompletion;
        _shellReadyCompletion = null;
        completion?.TrySetResult(true);
    }

    private void CloseLoadingWindow()
    {
        var loadingThread = _loadingThread;
        _loadingThread = null;
        if (loadingThread is null)
            return;

        try { loadingThread.Dispose(); } catch { }
    }

    private void StopShellBuildTimer()
    {
        var timer = _shellBuildTimer;
        _shellBuildTimer = null;
        if (timer is null)
            return;

        timer.Stop();
        timer.Tick -= OnShellBuildTick;
        timer.Dispose();
    }

    private void CancelShellBuild()
    {
        StopShellBuildTimer();
        _shellBuildSteps = null;
        _initializing = false;
        CloseLoadingWindow();
        var completion = _shellReadyCompletion;
        _shellReadyCompletion = null;
        completion?.TrySetResult(false);
    }

    private void FailShellBuild(Exception exception)
    {
        StopShellBuildTimer();
        _shellBuildSteps = null;
        _initializing = false;
        _log.Warn("Shell initialization failed: " + exception.Message);
        CloseLoadingWindow();
        if (!IsDisposed && !_closing && Opacity <= 0)
            Opacity = 1;
        var completion = _shellReadyCompletion;
        _shellReadyCompletion = null;
        completion?.TrySetException(exception);
    }

    private async Task DiscoverGamePathAsync()
    {
        if (!string.IsNullOrWhiteSpace(_gamePath) || _closing)
            return;

        string? found;
        try
        {
            found = await Task.Run(() => BfvLocator.FindInstalled());
        }
        catch (Exception ex)
        {
            if (!_closing)
                _log.Warn("Automatic BFV discovery failed: " + ex.Message);
            return;
        }

        if (string.IsNullOrWhiteSpace(found) || _closing || IsDisposed ||
            !string.IsNullOrWhiteSpace(_gamePath))
        {
            return;
        }

        _gamePath = found;
        _settings.BfvPath = found;
        if (_bfvPathBox is { IsDisposed: false } && string.IsNullOrWhiteSpace(_bfvPathBox.Text))
            _bfvPathBox.Text = found;
        UpdateStatusLabels();
    }

    private async void MainForm_Shown(object? sender, EventArgs e)
    {
        if (_closing || IsDisposed)
            return;

        // Make sure the compact window size survived initial DPI handling. This
        // window is the taskbar entry; the visible loading window is hosted by
        // its own STA thread and uses the same bounds.
        UiFonts.SetActiveDpi(DeviceDpi);
        ApplyLoadingWindowMetrics();
        try
        {
            var loadingScale = GetLoadingUiScale();
            var loadingBounds = new Rectangle(PointToScreen(Point.Empty), ClientSize);
            _loadingThread = new LauncherLoadingThread(Handle, loadingBounds, loadingScale);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not start the loading window thread: " + ex.Message);
        }

        _log.Info($"Window shown after {Program.StartupWatch.ElapsedMilliseconds} ms.");
        // Re-assert the icon once the message loop is running so Explorer
        // refreshes any generic launch placeholder it created earlier.
        AppIcon.Apply(this);

        var loadingThread = _loadingThread;
        if (loadingThread is not null)
        {
            var shownTask = loadingThread.Shown;
            var completed = await Task.WhenAny(shownTask, Task.Delay(TimeSpan.FromSeconds(2)));
            var loaderShown = completed == shownTask && await shownTask;
            if (_closing || IsDisposed)
            {
                CloseLoadingWindow();
                return;
            }
            if (loaderShown)
                _log.Info($"Loading window shown after {Program.StartupWatch.ElapsedMilliseconds} ms.");
            else
            {
                _log.Warn("The loading window did not start; continuing without a loading surface.");
                CloseLoadingWindow();
            }
        }

        var shellReady = await InitializeShellAsync();
        if (!shellReady || _closing || IsDisposed)
            return;

        _log.Info($"Tonga-Pilot started (independent rewrite {LauncherVersion.Number} HUD, modular pages).");
        _log.Info($"UI scale: DeviceDpi={DeviceDpi}, ClientSize={ClientSize}.");
        _log.Info($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        _log.Info($"Tonga.cfg: {_paths.ConfigPath}");
        _log.Info($"Launcher settings: {_paths.LauncherSettingsPath}");
        _log.Info($"Launcher log: {_paths.LauncherLogPath}");
        _log.Info($"Launcher data: {_paths.LauncherDataDirectory} (portable={_paths.IsPortableLauncherData})");
        _log.Info($"Room profile: {_paths.RoomProfilePath}");
        _log.Info($"Server rules profile: {_paths.ServerSettingsProfilePath}");
        if (_paths.CanImportPortableLauncherData)
            _log.Info($"Legacy portable launcher data directory: {_paths.LegacyPortableLauncherDataDirectory}");
        if (_paths.CanImportLegacyLauncherData)
            _log.Info($"Legacy launcher data directory: {_paths.LegacyLauncherDataDirectory}");
        _log.Info($"Tonga.dll: {_runtimeDllPath ?? "(not found)"}");
        _log.Info($"Tonga.dll defaults: launcher={_paths.LauncherRuntimeDllPath}; TONGA data={_paths.InstalledRuntimeDllPath}");

        if (_configLoadErrors.Count > 0)
        {
            _log.Warn("Tonga.cfg could not be parsed; using empty in-memory configuration.");
            foreach (var error in _configLoadErrors)
                _log.Warn("Tonga.cfg error: " + error);
            UiMessageBox.Show(this,
                Loc.T("配置文件无法读取，已使用默认设置。原文件未被修改。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // 状态在 BindUiFromSources 中已初始化；这里不重复刷新，避免窗口显示后再次重排闪烁。
        if (_closing)
            return;

        if (_uiSmokeTest)
        {
            await RunUiSmokeSequenceAsync();
            return;
        }

        ShowLauncherUpdateResultIfAny();
        CleanupLauncherUpdateCache();
        if (_settings.AutoCheckLauncherUpdates)
            _ = CheckLauncherUpdatesAsync(manual: false);
        _ = CheckBotPluginUpdatesAsync(manual: false);

        SchedulePagePrewarm();
        ScheduleUiCacheWarm();

        await HandlePendingLinksAsync();
        if (!_closing && TongaUri.TryFind(_initialArguments, out TongaLink link))
        {
            // A link can be handled before the feature UI is unlocked, so the
            // online-list handler has to exist even when no game start was
            // requested yet. This is the only startup path allowed to build
            // the deferred pages eagerly.
            EnsureFeaturePagesBuilt();
            if (_pages.Find<ITongaLinkHandler>() is { } linkHandler)
                await linkHandler.HandleLinkAsync(link);
        }
    }

    private async Task HandlePendingLinksAsync()
    {
        if (_pendingLinks.Count == 0)
            return;
        EnsureFeaturePagesBuilt();
        while (_pendingLinks.Count > 0)
        {
            if (_closing || IsDisposed)
                return;
            var link = _pendingLinks.Dequeue();
            if (_pages.Find<ITongaLinkHandler>() is { } linkHandler)
                await linkHandler.HandleLinkAsync(link);
        }
    }

    private void OnForwardedArguments(string[] arguments)
    {
        if (_closing)
            return;

        var hasLink = TongaUri.TryFind(arguments, out TongaLink link);
        PostToUi(() =>
        {
            if (_closing)
                return;
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Show();
            Activate();
            BringToFront();

            if (!hasLink)
                return;

            if (!_shellInitialized)
            {
                _pendingLinks.Enqueue(link);
                return;
            }

            EnsureFeaturePagesBuilt();
            if (_pages.Find<ITongaLinkHandler>() is { } linkHandler)
                _ = linkHandler.HandleLinkAsync(link);
        });
    }

    private void PostToUi(Action action)
    {
        if (_closing || IsDisposed)
            return;
        try
        {
            if (IsHandleCreated && InvokeRequired)
                BeginInvoke(action);
            else
                action();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void UpdateStatusLabels()
    {
        if (_gameStatusLabel is null)
            return;

        if (_game is not null)
        {
            try
            {
                _game.Refresh();
                if (_game.HasExited)
                    _trackedGameExitWatcher.PollForExit();
            }
            catch
            {
                _trackedGameExitWatcher.PollForExit();
            }
        }

        if (_game is not null)
        {
            ClearObservedGame();
            _gameStatusSource = "游戏: 运行中 PID {0}";
            _gameStatusArgs = new object?[] { _game.Id };
            _gameStatusColor = UiTheme.Success;
        }
        else
        {
            var running = BfvLocator.FindRunning();
            if (running is null)
            {
                ClearObservedGame();
                _gameStatusSource = "游戏: 未运行";
                _gameStatusArgs = Array.Empty<object?>();
                _gameStatusColor = UiTheme.TextMuted;
            }
            else
            {
                ObserveRunningGame(running.Pid);
                _gameStatusSource = running.TongaModuleState switch
                {
                    TongaModuleState.Loaded => "游戏: 运行中 PID {0} Tonga.dll",
                    TongaModuleState.Unknown => "游戏: 运行中 PID {0} 模块不可读",
                    _ => "游戏: 运行中 PID {0}"
                };
                _gameStatusArgs = new object?[] { running.Pid };
                _gameStatusColor = UiTheme.Success;
            }
        }

        if (_rcon is null)
        {
            _rconStatusSource = "控制: 未连接";
            _rconStatusArgs = Array.Empty<object?>();
            _rconStatusColor = UiTheme.TextMuted;
        }
        else
        {
            _rconStatusSource = _rcon.IsAuthenticated
                ? "控制: 已连接 {0}:{1}"
                : "控制: 连接已断开";
            _rconStatusArgs = _rcon.IsAuthenticated
                ? new object?[] { _rcon.Host, _rcon.Port }
                : Array.Empty<object?>();
            _rconStatusColor = _rcon.IsAuthenticated ? UiTheme.Success : UiTheme.Error;
        }

        RefreshStatusTextLabels();
        UpdateStartPageState();
    }

    /// <summary>
    /// Re-renders the cached status snapshot in the active language. Switching
    /// language must not rescan processes or inspect game modules.
    /// </summary>
    private void RefreshStatusTextLabels()
    {
        if (_gameStatusLabel is not null)
        {
            _gameStatusLabel.Tag = null;
            _gameStatusLabel.Text = _gameStatusArgs.Length == 0
                ? Loc.T(_gameStatusSource)
                : Loc.F(_gameStatusSource, _gameStatusArgs);
            _gameStatusLabel.ForeColor = _gameStatusColor;
        }

        if (_rconStatusLabel is not null)
        {
            _rconStatusLabel.Tag = null;
            _rconStatusLabel.Text = _rconStatusArgs.Length == 0
                ? Loc.T(_rconStatusSource)
                : Loc.F(_rconStatusSource, _rconStatusArgs);
            _rconStatusLabel.ForeColor = _rconStatusColor;
        }

        if (_launcherVersionLabel is not null)
        {
            _launcherVersionLabel.Tag = null;
            _launcherVersionLabel.Text = Loc.F("启动器版本: {0}", LauncherVersion.Display);
        }
    }

    private void ApplyLanguage()
    {
        if (_closing || IsDisposed)
            return;

        var pageViews = new List<Control> { _startTab, _settingsTab };
        foreach (var page in _pages.Pages)
            pageViews.Add(page.View);
        var states = new List<(AppPage Page, object? State)>();
        foreach (var page in _pages.Pages)
            states.Add((page, page.CaptureLanguageState()));

        _applyingLanguage = true;
        SuspendLayout();
        foreach (var page in pageViews)
            UiLocalization.SuspendLayoutTree(page);
        UiLocalization.SuspendLayoutTree(_header);
        UiLocalization.SuspendLayoutTree(_actionBar);
        UiLocalization.SuspendLayoutTree(_statusStrip);
        try
        {
            foreach (var page in pageViews)
                UiLocalization.Apply(page);
            UiLocalization.Apply(_header);
            UiLocalization.Apply(_actionBar);
            UiLocalization.Apply(_statusStrip);
            Text = Loc.T("Tonga-Pilot - 独立启动器");
            RefreshWindowButtonAccessibility();

            SyncLanguageSelectors();
            UpdateDllHashLabel();
            RefreshStatusTextLabels();
            RefreshStartStatusText();
            if (_startGameButton is { IsDisposed: false })
                _startGameButton.RefreshLocalization();

            _botPluginCard?.RefreshLanguage();
            _launcherUpdateCard?.RefreshLanguage();
            _startPageCanvas?.RefreshLanguage();

            // Pages own their localized dynamic text and preserve their own
            // map/mode selections. The shell never touches page controls.
            foreach (var (page, state) in states)
            {
                page.RefreshLanguage();
                page.RestoreLanguageState(state);
            }
        }
        finally
        {
            var selected = _tabs?.SelectedTab;
            foreach (var page in pageViews)
            {
                var isSelected = ReferenceEquals(page, selected);
                UiLocalization.ResumeLayoutTree(page, isSelected);
                if (isSelected)
                    _deferredLanguagePages.Remove(page);
                else
                    _deferredLanguagePages.Add(page);
            }
            UiLocalization.ResumeLayoutTree(_header, true);
            UiLocalization.ResumeLayoutTree(_actionBar, true);
            UiLocalization.ResumeLayoutTree(_statusStrip, true);
            ResumeLayout(true);
            PerformLayout();
            selected?.PerformLayout();
            _applyingLanguage = false;
        }
    }

    private bool SaveLauncherSettingsFromUi()
    {
        if (_closing && _bfvPathBox is null)
            return false;

        try
        {
            if (!_closing && !TryValidateBotPluginRepository(showError: true))
                return false;
            if (!_closing && !TryValidateLauncherUpdateRepository(showError: true))
                return false;

            var previousRepository = BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl);
            var repository = previousRepository;
            if (BotPluginRepository.TryParse(_botPluginRepositoryBox.Text, out var parsed) &&
                parsed is not null)
                repository = parsed;
            var repositoryChanged = !string.Equals(
                previousRepository.Url, repository.Url, StringComparison.OrdinalIgnoreCase);
            if (repositoryChanged && _botPluginOperationRunning && !_closing)
            {
                UiMessageBox.Show(this,
                    Loc.T("人机插件操作进行中，请完成后再更换仓库。"),
                    Loc.T("人机仓库"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            var previousLauncherUpdateRepository =
                LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl);
            var launcherUpdateRepository = previousLauncherUpdateRepository;
            if (LauncherUpdateRepository.TryParse(_launcherUpdateRepositoryBox.Text,
                    out var parsedLauncherUpdateRepository) &&
                parsedLauncherUpdateRepository is not null)
            {
                launcherUpdateRepository = parsedLauncherUpdateRepository;
            }
            var launcherUpdateRepositoryChanged = !string.Equals(
                previousLauncherUpdateRepository.Url,
                launcherUpdateRepository.Url,
                StringComparison.OrdinalIgnoreCase);
            if (launcherUpdateRepositoryChanged && _launcherUpdateOperationRunning && !_closing)
            {
                UiMessageBox.Show(this,
                    Loc.T("启动器更新操作进行中，请完成后再更换更新仓库。"),
                    Loc.T("更新仓库"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            var autoCheckLauncherUpdates = _launcherUpdateAutoCheck.Checked;
            var autoCheckLauncherUpdatesChanged =
                autoCheckLauncherUpdates != _settings.AutoCheckLauncherUpdates;

            _settings.BfvPath = _bfvPathBox.Text.Trim();
            _settings.TongaDllPath = _dllPathBox.Text.Trim();
            _settings.BotPluginRepositoryUrl = repository.Url;
            _settings.LauncherUpdateRepositoryUrl = launcherUpdateRepository.Url;
            _settings.AutoCheckLauncherUpdates = autoCheckLauncherUpdates;
            _settings.ControlHost = string.IsNullOrWhiteSpace(_controlHostBox.Text) ? "127.0.0.1" : _controlHostBox.Text.Trim();
            _settings.ControlPort = (int)_controlPortNumeric.Value;
            _settings.RconAuthTimeoutSeconds = (int)_rconAuthTimeoutNumeric.Value;
            if (!_closing && !string.Equals(_botPluginRepositoryBox.Text, repository.Url, StringComparison.Ordinal))
                _botPluginRepositoryBox.Text = repository.Url;
            if (!_closing && !string.Equals(_launcherUpdateRepositoryBox.Text,
                    launcherUpdateRepository.Url, StringComparison.Ordinal))
            {
                _launcherUpdateRepositoryBox.Text = launcherUpdateRepository.Url;
            }
            _pages.SaveToSettings();
            _settings.MaxPages = Math.Clamp(_settings.MaxPages, 1, TongaApiClient.DefaultMaxPages);
            _settings.Save(_paths.LauncherSettingsPath);
            if (!_closing)
            {
                if (repositoryChanged)
                    OnBotPluginRepositoryChanged();
                else
                    RefreshBotPluginLocalState();
                if (launcherUpdateRepositoryChanged)
                    OnLauncherUpdateRepositoryChanged();
                else if (autoCheckLauncherUpdates && autoCheckLauncherUpdatesChanged &&
                         !_launcherUpdateOperationRunning)
                {
                    _ = CheckLauncherUpdatesAsync(manual: false);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn("Could not save launcher settings: " + ex.Message);
            return false;
        }
    }

    private void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_closing)
            return;
        if (_exitGameShutdownInProgress)
        {
            e.Cancel = true;
            return;
        }

        var closeTrackedGame = false;
        if (!_launcherUpdateApplying && !_exitConfirmationPassed && _shellInitialized)
        {
            if (!_uiSmokeTest &&
                e.CloseReason == CloseReason.UserClosing &&
                HasRunningTrackedGame())
            {
                if (!ExitGameDialog.Confirm(this))
                {
                    e.Cancel = true;
                    return;
                }

                closeTrackedGame = true;
            }

            if (!_pages.ConfirmClose())
            {
                e.Cancel = true;
                return;
            }
        }

        if (closeTrackedGame)
        {
            e.Cancel = true;
            _exitGameShutdownInProgress = true;
            try
            {
                BeginInvoke(new Action(() => _ = ShutdownTrackedGameAndCloseAsync()));
                return;
            }
            catch (InvalidOperationException)
            {
                // The window is already going away; do not leave the close stuck.
                _exitGameShutdownInProgress = false;
                e.Cancel = false;
            }
        }

        _closing = true;
        StopAtomicUiFrameCompositing();
        UiInteractiveResize.End();
        ShutdownBackdropRefresh();
        ShutdownUiCacheWarm();
        _dpiRefreshTimer.Stop();
        _dpiRefreshTimer.Dispose();
        StopFeaturePageBuild();
        StopRuntimeStatusMonitoring();
        CancelShellBuild();
        CloseLoadingWindow();
        if (_launchMethodMenu is { IsDisposed: false } launchMenu)
            launchMenu.Close();
        _launchMethodMenu = null;
        _prewarmer?.Dispose();
        _prewarmer = null;
        if (_shellInitialized)
            SaveLauncherSettingsFromUi();
        DisposeLauncherUpdateResources();
        _pages.NotifyFeatureAccessChanged(false);
        _roomSession.Clear();
        _joinedRoom.Clear();
        _lanJoinedRoom.Clear();
        RestoreEaac("Launcher exit", showError: false);
        try { _instance.ArgumentsReceived -= OnForwardedArguments; } catch { }
        try { _lifetime.Cancel(); } catch { }

        if (_rcon is not null)
        {
            var rcon = _rcon;
            _rcon = null;
            try { rcon.DisposeAsync().AsTask().Wait(1500); } catch { }
        }

        _pages.Dispose();
        try { _http.Dispose(); } catch { }
        try { _game?.Dispose(); } catch { }
        _game = null;
    }

    AppPaths ILauncherHost.Paths => _paths;
    LauncherSettings ILauncherHost.Settings => _settings;
    LauncherRoomProfile ILauncherHost.RoomProfile => _roomProfile;
    ServerSettingsProfile ILauncherHost.ServerSettingsProfile => _serverSettingsProfile;
    TongaConfig ILauncherHost.Config => _config;
    LauncherLog ILauncherHost.Log => _log;
    TongaApiClient ILauncherHost.Api => _api;
    CancellationToken ILauncherHost.Lifetime => _lifetime.Token;
    bool ILauncherHost.IsFeatureUiShown => _featureUiShown;
    bool ILauncherHost.IsRconAuthenticated => _rcon?.IsAuthenticated == true;
    bool ILauncherHost.RuntimeSupportsLanMode => LanRuntimeMode.RuntimeSupportsLan(_runtimeDllPath);
    Control ILauncherHost.UiRoot => this;
    DirectoryStatus ILauncherHost.DirectoryStatus => _directoryStatus;
    HostRoomSession ILauncherHost.RoomSession => _roomSession;
    JoinedRoomSession ILauncherHost.JoinedRoom => _joinedRoom;
    LanJoinedRoomSession ILauncherHost.LanJoinedRoom => _lanJoinedRoom;
    LanRoomSession ILauncherHost.LanSession => _lanSession;
    RconRoomRoster ILauncherHost.RoomRoster => _roomRoster;
    RuntimeSettingsSnapshot? ILauncherHost.RuntimeSettings => Volatile.Read(ref _runtimeSettings);
    RuntimeConsoleFeedback? ILauncherHost.RuntimeConsoleFeedback => Volatile.Read(ref _runtimeConsoleFeedback);

    Task<bool> ILauncherHost.EnsureRuntimeAsync() => EnsureRuntimeAsync();

    Task ILauncherHost.LeaveJoinedRoomAsync() => LeaveJoinedRoomAsync();

    async Task ILauncherHost.SendRconAsync(JsonObject command, CancellationToken cancellationToken)
    {
        var rcon = _rcon;
        if (rcon is null || !rcon.IsAuthenticated)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        var token = cancellationToken == default ? _lifetime.Token : cancellationToken;
        if (!await _hostSettingsOperation.WaitAsync(0, token))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            await rcon.SendAsync(command, token);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    async Task<HostStartResult> ILauncherHost.StartHostAsync(HostSettings host, ServerSettingsProfile rules, Action? beforeServer)
    {
        var rcon = _rcon;
        if (rcon?.IsAuthenticated != true)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        if (!await _hostSettingsOperation.WaitAsync(0, _lifetime.Token))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            return await HostStartSequence.RunAsync(host, rules,
                ((ILauncherHost)this).SaveServerSettingsProfile,
                (profile, token) => rcon.ApplyServerRulesAsync(profile, token),
                rcon.SendAsync, beforeServer, _lifetime.Token);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    async Task ILauncherHost.ApplyServerRulesAsync(ServerSettingsProfile rules)
    {
        var rcon = _rcon;
        if (rcon?.IsAuthenticated != true)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        if (!await _hostSettingsOperation.WaitAsync(0, _lifetime.Token))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            await rcon.ApplyServerRulesAsync(rules, _lifetime.Token);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    void ILauncherHost.Navigate(string pageId) => ShowFeaturePage(pageId);

    void ILauncherHost.SaveRoomProfile(LauncherRoomProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        LauncherRoomProfileStore.Save(_paths.RoomProfilePath, profile);
        _roomProfile = profile;
    }

    void ILauncherHost.SaveServerSettingsProfile(ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        // Persist the room-owned pre-round value before removing its old rule alias.
        if (_serverSettingsProfile.LegacyDisablePreRound is not null)
            LauncherRoomProfileStore.Save(_paths.RoomProfilePath, _roomProfile);
        ServerSettingsProfileStore.Save(_paths.ServerSettingsProfilePath, profile);
        _serverSettingsProfile = profile;
    }

    private LauncherRoomProfile LoadRoomProfile()
    {
        try
        {
            var profile = LauncherRoomProfileStore.Load(_paths.RoomProfilePath, _serverSettingsProfile);
            if (profile is not null)
            {
                if (string.IsNullOrWhiteSpace(profile.ServerName))
                    profile.ServerName = LauncherRoomProfile.CreateDefaultServerName();
                LauncherRoomProfileStore.Save(_paths.RoomProfilePath, profile);
                return profile;
            }

            var defaults = LauncherRoomProfile.CreateDefault();
            defaults.DisablePreRound = _serverSettingsProfile.LegacyDisablePreRound ?? defaults.DisablePreRound;
            LauncherRoomProfileStore.Save(_paths.RoomProfilePath, defaults);
            return defaults;
        }
        catch (Exception ex)
        {
            _log.Warn("Could not load the launcher room profile; defaults are in use. " + ex.Message);
            return LauncherRoomProfile.CreateDefault();
        }
    }

    private ServerSettingsProfile LoadServerSettingsProfile()
    {
        try
        {
            return ServerSettingsProfileStore.Load(_paths.ServerSettingsProfilePath)
                   ?? ServerSettingsProfile.CreateDefault();
        }
        catch (Exception ex)
        {
            _log.Warn("Could not load the server settings profile; defaults are in use. " + ex.Message);
            return ServerSettingsProfile.CreateDefault();
        }
    }

}
