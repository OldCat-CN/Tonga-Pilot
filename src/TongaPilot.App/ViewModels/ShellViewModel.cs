using System.ComponentModel;
using System.Globalization;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace TongaPilot.ViewModels;

public sealed record ThemeChoice(string Key, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Shell state and navigation coordinator. It owns page view models (never
/// page views), the navigation history and the auth-dependent navigation
/// gates. Views only render the current state.
/// </summary>
public sealed class ShellViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly AppLaunchState _launch;
    private readonly NavigationHistory _history = new();
    private readonly Dictionary<string, IPageViewModel> _pages = new(StringComparer.Ordinal);
    private IPageViewModel? _currentPage;
    private bool _featureUnlocked;
    private bool _handlingLoss;
    private bool _disposed;
    private bool _navigating;
    private bool _returningToStart;

    internal ShellViewModel(LauncherContext context, AppLaunchState launch)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        Start = new StartPageViewModel(context);
        Settings = new SettingsViewModel(context);
        Help = new HelpViewModel(context);
        MainMenu = new MainMenuViewModel(context);
        OnlineHost = new OnlineHostViewModel(context);
        OnlineRoom = new OnlineRoomViewModel(context);
        OnlineServers = new OnlineServersViewModel(context);
        OnlineRoomDetail = new OnlineRoomDetailViewModel(context);
        LanHost = new LanHostViewModel(context);
        LanRoom = new LanRoomViewModel(context);
        LanBrowse = new LanBrowseViewModel(context);
        LanRoomDetail = new LanRoomDetailViewModel(context);
        Rotation = new RotationViewModel(context);
        ServerSettings = new ServerSettingsViewModel(context);
        BotBehavior = new BotBehaviorViewModel(context);
        Console = new ConsoleViewModel(context);
        Mods = new ModsViewModel(context);
        Catalog = new ModCatalogViewModel(context)
        {
            AutoRefreshOnActivate = !_launch.IsSmokeTest
        };
        AppliedMods = new AppliedModsViewModel(context);
        LanModList = new LanModListViewModel(context);
        Register(Start);
        Register(Settings);
        Register(Help);
        Register(MainMenu);
        Register(OnlineHost);
        Register(OnlineRoom);
        Register(OnlineServers);
        Register(OnlineRoomDetail);
        Register(LanHost);
        Register(LanRoom);
        Register(LanBrowse);
        Register(LanRoomDetail);
        Register(Rotation);
        Register(ServerSettings);
        Register(BotBehavior);
        Register(Console);
        Register(Mods);
        Register(Catalog);
        Register(AppliedMods);
        Register(LanModList);
        WireNavigation(Start);
        WireNavigation(MainMenu);
        WireNavigation(OnlineHost);
        WireNavigation(OnlineRoom);
        WireNavigation(OnlineServers);
        WireNavigation(LanHost);
        WireNavigation(LanRoom);
        WireNavigation(LanBrowse);
        WireNavigation(Mods);
        WireNavigation(Catalog);
        WireNavigation(AppliedMods);
        WireNavigation(LanModList);
        Settings.IsBotOperationRunning = () => Start.Bot.IsOperationRunning;
        MainMenu.SetBotBehaviorAvailability(() => Start.Bot.BehaviorSlidersInstalled);
        Start.Bot.PropertyChanged += OnBotPluginChanged;
        Settings.IsLauncherUpdateOperationRunning = () => Start.Update.IsOperationRunning;
        Settings.OnBotRepositoryChangedAsync = () => Start.Bot.OnRepositoryChangedAsync();
        if (!_launch.IsSmokeTest)
        {
            Settings.FetchBotBranchesAsync = (repositoryUrl, mirrorUrl, cancellationToken) =>
                Start.Bot.FetchBranchesAsync(repositoryUrl, mirrorUrl, cancellationToken);
            Settings.FetchModCatalogBranchesAsync = (repositoryUrl, mirrorUrl, cancellationToken) =>
                context.FetchModCatalogBranchesAsync(repositoryUrl, mirrorUrl, cancellationToken);
        }
        Settings.OnLauncherUpdateRepositoryChangedAsync = async () =>
        {
            Start.Update.ResetForRepository(
                context.Settings.LauncherUpdateRepositoryUrl,
                context.Settings.LauncherUpdateMirrorUrl);
            await Start.Update.CheckAsync(manual: true);
        };
        Settings.OnAutoCheckEnabledAsync = () => Start.Update.CheckAsync(manual: false);
        Settings.OnBotLocalRefreshAsync = () => Start.Bot.RefreshLocalStateAsync();

        _context.Runtime.AccessChanged += OnAccessChanged;
        _context.Runtime.StatusChanged += OnRuntimeStatusChanged;
        _context.Runtime.CleanupSuggestedChanged += OnRuntimeStatusChanged;
        _context.Presence.Changed += OnPresenceChanged;
        _context.JoinedRoom.Changed += OnSessionChanged;
        _context.LanJoinedRoom.Changed += OnSessionChanged;
        _context.RoomSession.Changed += OnHostSessionChanged;
        _context.LanSession.Changed += OnHostSessionChanged;
        _context.Localization.LanguageChanged += OnLanguageChanged;
        LanguageOptions = LauncherLocalization.SupportedLanguages.ToList();
        ThemeOptions = BuildThemeOptions();
        _history.Reset(PageIds.Start);
        _currentPage = Start;
    }

    public StartPageViewModel Start { get; }
    public SettingsViewModel Settings { get; }
    public HelpViewModel Help { get; }
    public MainMenuViewModel MainMenu { get; }
    public OnlineHostViewModel OnlineHost { get; }
    public OnlineRoomViewModel OnlineRoom { get; }
    public OnlineServersViewModel OnlineServers { get; }
    public OnlineRoomDetailViewModel OnlineRoomDetail { get; }
    public LanHostViewModel LanHost { get; }
    public LanRoomViewModel LanRoom { get; }
    public LanBrowseViewModel LanBrowse { get; }
    public LanRoomDetailViewModel LanRoomDetail { get; }
    public RotationViewModel Rotation { get; }
    public ServerSettingsViewModel ServerSettings { get; }
    public BotBehaviorViewModel BotBehavior { get; }
    public ConsoleViewModel Console { get; }
    public ModsViewModel Mods { get; }
    public ModCatalogViewModel Catalog { get; }
    public AppliedModsViewModel AppliedMods { get; }
    public LanModListViewModel LanModList { get; }

    public event EventHandler? PageChanged;
    public event EventHandler? NavigationStateChanged;
    public event EventHandler? ThemeChangeRequested;

    public IPageViewModel? CurrentPage => _currentPage;
    public string CurrentPageId => _currentPage?.PageId ?? PageIds.Start;
    public string WindowTitle => T("Tonga-Pilot - 独立启动器");
    public string CurrentPageTitle => _currentPage?.Title ?? string.Empty;
    public bool FeatureUnlocked => _featureUnlocked;
    public bool IsHostingOnline => _context.RoomSession.Current is not null;
    public bool IsHostingLan => _context.LanSession.Current is not null;
    public bool IsHosting => IsHostingOnline || IsHostingLan;
    public bool HasJoinedRoom => _context.JoinedRoom.Current is not null || _context.LanJoinedRoom.Current is not null;
    public bool CanGoBack => _history.CanGoBack();
    public bool ShowCloseRoom => _featureUnlocked && IsHosting &&
        (IsHostingOnline ? CurrentPageId == PageIds.RoomConsole :
            CurrentPageId is PageIds.LanRoom or PageIds.LanSetup);
    public bool ShowReturnRoomConsole => _featureUnlocked && IsHosting &&
        CurrentPageId is PageIds.Console or PageIds.Rotation or PageIds.ServerSettings or PageIds.BotBehavior;
    public bool ShowReturnToStart => _featureUnlocked && CurrentPageId == PageIds.MainMenu;
    public bool ShowReturnToMain => _featureUnlocked && CurrentPageId != PageIds.MainMenu &&
        (CurrentPageId is PageIds.AppliedMods or PageIds.LanModList ||
         (!ShowCloseRoom && !ShowReturnRoomConsole && _history.PeekBack() != PageIds.MainMenu));
    // Settings and Help are reachable before the runtime unlocks. Keep Back
    // available on every recordable page except the Main Menu and room-control
    // pages, matching the old WinForms navigation chrome.
    public bool ShowBack => CurrentPageId != PageIds.MainMenu && !ShowCloseRoom && CanGoBack;

    public string GameStatusText => _context.Runtime.GameStatusText;
    public RuntimeStatusSeverity GameStatusSeverity => _context.Runtime.GameStatusSeverity;
    public string RconStatusText => _context.Runtime.RconStatusText;
    public RuntimeStatusSeverity RconStatusSeverity => _context.Runtime.RconStatusSeverity;
    public Brush GameStatusBrush => StatusBrush(_context.Runtime.GameStatusSeverity);
    public Brush RconStatusBrush => StatusBrush(_context.Runtime.RconStatusSeverity);
    public string VersionText => F("启动器版本: {0}", _context.Version.Display);
    public string OnlineCountLabel => T("当前在线");
    public string OnlineCountValue => _context.Presence.OnlineCount is int online
        ? online.ToString("N0", CultureInfo.InvariantCulture)
        : "—";
    public string OnlineIndicatorName => OnlineCountLabel + ": " + OnlineCountValue;
    public string GitHubUrl => "https://github.com/OldCat-CN/Tonga-Pilot";

    private static Brush StatusBrush(RuntimeStatusSeverity severity) => new SolidColorBrush(severity switch
    {
        RuntimeStatusSeverity.Success => Color.FromArgb(255, 92, 242, 195),
        RuntimeStatusSeverity.Error => Color.FromArgb(255, 255, 99, 119),
        RuntimeStatusSeverity.Warning => Color.FromArgb(255, 255, 203, 125),
        RuntimeStatusSeverity.Info => Color.FromArgb(255, 0, 224, 244),
        _ => Color.FromArgb(255, 176, 220, 233)
    });

    public IReadOnlyList<LauncherLanguageOption> LanguageOptions { get; private set; }
    public IReadOnlyList<ThemeChoice> ThemeOptions { get; private set; }

    public LauncherLanguageOption? SelectedLanguage
    {
        get => LanguageOptions.FirstOrDefault(option =>
            string.Equals(option.Code, LauncherLocalization.CurrentLanguage, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is null || string.Equals(value.Code, LauncherLocalization.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                return;
            _context.Log.Info($"Language switched to {value.Code}; connections and drafts are preserved.");
            _context.SetLanguage(value.Code);
        }
    }

    public ThemeChoice? SelectedTheme
    {
        get => ThemeOptions.FirstOrDefault(option =>
            string.Equals(option.Key, _context.Settings.Theme, StringComparison.Ordinal));
        set
        {
            if (value is null || string.Equals(value.Key, _context.Settings.Theme, StringComparison.Ordinal))
                return;
            _context.SetTheme(value.Key);
            _context.Log.Info("Theme preference set to " + value.Key + ".");
            OnPropertyChanged(nameof(SelectedTheme));
            ThemeChangeRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    public string SelectedThemeKey => _context.Settings.Theme;

    private static IReadOnlyList<ThemeChoice> BuildThemeOptions() => new[]
    {
        new ThemeChoice(LauncherSettings.SystemTheme, T("跟随系统")),
        new ThemeChoice(LauncherSettings.LightTheme, T("浅色")),
        new ThemeChoice(LauncherSettings.DarkTheme, T("深色"))
    };

    public void Register(IPageViewModel page)
    {
        if (!_pages.TryAdd(page.PageId, page))
            throw new InvalidOperationException($"Duplicate page id: {page.PageId}");
        if (page is LocalizedViewModelBase localizedPage)
            localizedPage.OpenConsoleRequested = OpenConsoleAsync;
    }

    private void WireNavigation(object page)
    {
        Func<string, Task> navigate = async pageId => { await NavigateAsync(pageId); };
        switch (page)
        {
            case StartPageViewModel start: start.NavigateRequested = navigate; break;
            case MainMenuViewModel menu: menu.NavigateRequested = navigate; break;
            case OnlineHostViewModel onlineHost: onlineHost.NavigateRequested = navigate; break;
            case OnlineRoomViewModel onlineRoom: onlineRoom.NavigateRequested = navigate; break;
            case OnlineServersViewModel onlineServers: onlineServers.NavigateRequested = navigate; break;
            case LanHostViewModel lanHost: lanHost.NavigateRequested = navigate; break;
            case LanRoomViewModel lanRoom: lanRoom.NavigateRequested = navigate; break;
            case LanBrowseViewModel lanBrowse: lanBrowse.NavigateRequested = navigate; break;
            case LanRoomDetailViewModel lanDetail: lanDetail.NavigateRequested = navigate; break;
            case ModsViewModel mods: mods.NavigateRequested = navigate; break;
            case ModCatalogViewModel catalog: catalog.NavigateRequested = navigate; break;
            case AppliedModsViewModel appliedMods: appliedMods.NavigateRequested = navigate; break;
            case LanModListViewModel lanModList: lanModList.NavigateRequested = navigate; break;
        }
    }

    public IPageViewModel? FindPage(string pageId) =>
        _pages.TryGetValue(pageId, out var page) ? page : null;

    public IReadOnlyCollection<IPageViewModel> Pages => _pages.Values;

    public async Task InitializeAsync()
    {
        _history.Reset(PageIds.Start);
        _currentPage = Start;
        Start.OnActivated();
        PageChanged?.Invoke(this, EventArgs.Empty);
        if (!_launch.IsSmokeTest)
        {
            _context.Presence.Start();
            await Start.InitializeAsync().ConfigureAwait(true);
        }
        if (TongaUri.TryFind(_launch.Arguments, out TongaLink link))
            _ = HandleLinkAsync(link);
    }

    private async Task HandleLinkAsync(TongaLink link)
    {
        try
        {
            var outcome = await LinkFlow.HandleAsync(_context, link).ConfigureAwait(true);
            if (outcome == LinkOutcome.JoinRequested && _featureUnlocked)
                await NavigateAsync(PageIds.Console).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Error("Link handling failed: " + ex.Message);
        }
    }

    public async Task HandleForwardedArgumentsAsync(string[] arguments)
    {
        if (_disposed || !TongaUri.TryFind(arguments, out TongaLink link))
            return;
        await HandleLinkAsync(link).ConfigureAwait(true);
    }

    public async Task<bool> NavigateAsync(string pageId)
    {
        if (_disposed || _navigating)
            return false;
        if (!_pages.TryGetValue(pageId, out var target))
        {
            await _context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("页面当前不可用。"), UserMessageKind.Information)
                .ConfigureAwait(true);
            return false;
        }
        if (!CheckPageAccess(pageId, out var reason))
        {
            if (!string.IsNullOrEmpty(reason))
                await _context.Dialogs.ShowMessageAsync("Tonga-Pilot", reason, UserMessageKind.Information)
                    .ConfigureAwait(true);
            return false;
        }
        if (ReferenceEquals(target, _currentPage))
            return true;
        if (_currentPage is not null &&
            PageNavigationPolicy.RequiresLeaveConfirmation(_currentPage.PageId, pageId) &&
            !await _currentPage.ConfirmLeaveAsync().ConfigureAwait(true))
            return false;
        if (!await ConfirmLeavingJoinedRoomAsync(pageId).ConfigureAwait(true))
            return false;

        _navigating = true;
        try
        {
            _history.Navigate(pageId, recordCurrent: true, clearOnArrival: pageId is PageIds.MainMenu or PageIds.Start);
            await SwitchToAsync(target).ConfigureAwait(true);
            return true;
        }
        finally
        {
            _navigating = false;
        }
    }

    private async Task ForceNavigateAsync(string pageId, bool clearHistory = true)
    {
        if (!_pages.TryGetValue(pageId, out var target))
            return;
        if (clearHistory)
            _history.Reset(pageId);
        else
            _history.ReplaceCurrent(pageId);
        if (!ReferenceEquals(target, _currentPage))
            await SwitchToAsync(target).ConfigureAwait(true);
        else
            PageChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task SwitchToAsync(IPageViewModel target)
    {
        var previous = _currentPage;
        if (ReferenceEquals(previous, target))
            return;
        try { previous?.OnDeactivated(); } catch (Exception ex) { _context.Log.Warn("Page deactivate failed: " + ex.Message); }
        _currentPage = target;
        try { target.OnActivated(); } catch (Exception ex) { _context.Log.Warn("Page activate failed: " + ex.Message); }
        PageChanged?.Invoke(this, EventArgs.Empty);
        RaiseNavigationState();
        await Task.CompletedTask;
    }

    private async Task<bool> ConfirmLeavingJoinedRoomAsync(string targetPageId)
    {
        var joinedOnline = _context.JoinedRoom.Current;
        var joinedLan = _context.LanJoinedRoom.Current;
        if (joinedOnline is null && joinedLan is null)
            return true;
        var staysInDetail = joinedOnline is not null && targetPageId == PageIds.OnlineRoomDetail;
        if (!staysInDetail)
            staysInDetail = joinedLan is not null && targetPageId == PageIds.LanRoomDetail;
        if (!staysInDetail)
            staysInDetail = joinedLan is not null && targetPageId == PageIds.LanModList;
        if (staysInDetail)
            return true;
        if (!await _context.Dialogs.ConfirmAsync(T("退出房间"),
                T("确定要退出当前房间吗？\n\nBFV 不会被关闭。"), T("退出房间"), T("取消")).ConfigureAwait(true))
            return false;
        await _context.LeaveJoinedRoomAsync().ConfigureAwait(true);
        return true;
    }

    public async Task<bool> GoBackAsync()
    {
        if (_navigating)
            return false;
        while (true)
        {
            var candidateId = _history.PeekBack();
            if (candidateId is null)
            {
                RaiseNavigationState();
                return false;
            }
            if (!_pages.TryGetValue(candidateId, out var target) || !CheckPageAccess(candidateId, out _) ||
                ReferenceEquals(target, _currentPage))
            {
                // Drop unreachable entries without changing the active page,
                // then continue to the next accessible back target.
                _history.DiscardBack();
                continue;
            }
            if (_currentPage is not null &&
                !await _currentPage.ConfirmLeaveAsync().ConfigureAwait(true))
                return false;
            if (!await ConfirmLeavingJoinedRoomAsync(candidateId).ConfigureAwait(true))
                return false;
            _navigating = true;
            try
            {
                var pageId = _history.TakeBack();
                if (pageId is null || !_pages.TryGetValue(pageId, out var page))
                    return false;
                await SwitchToAsync(page).ConfigureAwait(true);
                return true;
            }
            finally
            {
                _navigating = false;
            }
        }
    }

    public bool CheckPageAccess(string pageId, out string? reason)
    {
        var allowed = LauncherAccessPolicy.CanEnterPage(
            pageId, _featureUnlocked, _context.IsRconAuthenticated,
            _context.RoomSession, _context.LanSession, _context.OnlineDetail, _context.LanDetail,
            out _, out var policyReason);
        reason = policyReason;
        return allowed;
    }

    public async Task ReturnToMainMenuAsync()
    {
        if (!_featureUnlocked)
            return;
        if (!await ConfirmLeavingJoinedRoomAsync(PageIds.MainMenu).ConfigureAwait(true))
            return;
        await NavigateAsync(PageIds.MainMenu).ConfigureAwait(true);
    }

    public async Task ReturnToStartAsync()
    {
        if (_returningToStart)
            return;
        _returningToStart = true;
        try
        {
            if (_featureUnlocked &&
                !await ReturnToStartFlow.ConfirmAndCloseTrackedGameAsync(
                    _context.Dialogs, _context.Runtime.ShutdownTrackedGameAsync).ConfigureAwait(true))
                return;
            await _context.Runtime.ReturnToStartAsync().ConfigureAwait(true);
            _featureUnlocked = false;
            await ForceNavigateAsync(PageIds.Start).ConfigureAwait(true);
            RaiseNavigationState();
        }
        finally
        {
            _returningToStart = false;
        }
    }

    public async Task CloseHostedRoomAsync()
    {
        if (!_featureUnlocked || !IsHosting)
            return;
        var message = T("将结束当前房主会话并让 BFV 返回大厅，不会关闭 BFV。继续？");
        if (!await _context.Dialogs.ConfirmAsync(T("关闭房间"), message, T("关闭房间"), T("取消")).ConfigureAwait(true))
            return;
        if (IsHostingOnline)
            await _context.CloseOnlineHostedRoomAsync().ConfigureAwait(true);
        else
            await _context.CloseLanHostedRoomAsync().ConfigureAwait(true);
        await NavigateAsync(PageIds.MainMenu).ConfigureAwait(true);
        RaiseNavigationState();
    }

    public async Task ReturnToRoomConsoleAsync()
    {
        if (_context.RoomSession.Current is not null)
            await NavigateAsync(PageIds.RoomConsole).ConfigureAwait(true);
        else if (_context.LanSession.Current is not null)
            await NavigateAsync(PageIds.LanRoom).ConfigureAwait(true);
    }

    public async Task OpenConsoleAsync() => await NavigateAsync(PageIds.Console).ConfigureAwait(true);

    public async Task OpenUrlAsync(string url)
    {
        try { await _context.Dialogs.OpenUrlAsync(url).ConfigureAwait(true); }
        catch (Exception ex) { _context.Log.Warn("Could not open link: " + ex.Message); }
    }

    public async Task HandleArgumentsAsync(string[] args)
    {
        if (!TongaUri.TryFind(args, out TongaLink link))
            return;
        await HandleLinkAsync(link).ConfigureAwait(true);
    }

    private void OnAccessChanged(object? sender, RuntimeAccessChangedEventArgs e)
    {
        _context.Dispatcher.Post(() => _ = HandleAccessChangedAsync(e));
    }

    private async Task HandleAccessChangedAsync(RuntimeAccessChangedEventArgs e)
    {
        try
        {
            if (e.Granted)
            {
                _featureUnlocked = true;
                foreach (var page in _pages.Values.Where(page => page.IsFeaturePage))
                    page.OnFeatureAccessChanged(true);
                RaiseNavigationState();
                await NavigateAsync(PageIds.MainMenu).ConfigureAwait(true);
                return;
            }

            var wasUnlocked = _featureUnlocked;
            _featureUnlocked = false;
            foreach (var page in _pages.Values.Where(page => page.IsFeaturePage))
            {
                try { page.OnFeatureAccessChanged(false); } catch (Exception ex) { _context.Log.Warn("Feature lock notification failed: " + ex.Message); }
            }
            if (wasUnlocked && _currentPage is { IsFeaturePage: true })
                await ForceNavigateAsync(PageIds.Start).ConfigureAwait(true);
            RaiseNavigationState();

            if (e.LossKind == RuntimeLossKind.None || _handlingLoss)
                return;
            _handlingLoss = true;
            try
            {
                if (e.LossKind == RuntimeLossKind.GameExited)
                {
                    await _context.Dialogs.ShowMessageAsync(T("游戏已退出"),
                        T("Battlefield V 已退出。\n\n启动器已返回启动页。请重新启动游戏。"),
                        UserMessageKind.Information).ConfigureAwait(true);
                }
                else
                {
                    await _context.Dialogs.ShowMessageAsync(T("控制连接已断开"),
                        T("与游戏的控制连接已断开。\n\n启动器已返回启动页。请完全退出 Battlefield V 并重新启动游戏。"),
                        UserMessageKind.Warning).ConfigureAwait(true);
                }
            }
            finally
            {
                _handlingLoss = false;
            }
        }
        catch (Exception ex)
        {
            _context.Log.Error("Access transition handling failed: " + ex.Message);
        }
    }

    private void OnRuntimeStatusChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(GameStatusText));
        OnPropertyChanged(nameof(GameStatusSeverity));
        OnPropertyChanged(nameof(GameStatusBrush));
        OnPropertyChanged(nameof(RconStatusText));
        OnPropertyChanged(nameof(RconStatusSeverity));
        OnPropertyChanged(nameof(RconStatusBrush));
        RaiseNavigationState();
    }

    private void OnPresenceChanged()
    {
        OnPropertyChanged(nameof(OnlineCountValue));
        OnPropertyChanged(nameof(OnlineIndicatorName));
    }

    private void OnBotPluginChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (UpdateProgressProperties.IsProgressFeedback(e.PropertyName))
            return;
        MainMenu.RefreshBotBehaviorAvailability();
    }

    private void OnSessionChanged(object? sender, EventArgs e) => RaiseNavigationState();

    private void OnHostSessionChanged(object? sender, EventArgs e)
    {
        RaiseNavigationState();
        BotBehavior.OnHostSessionChanged();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        // Native language names do not change with the selected UI language.
        // Keep the same option instances/collection so the global ComboBox
        // retains its selected item instead of resetting to the first row.
        ThemeOptions = BuildThemeOptions();
        OnPropertyChanged(nameof(ThemeOptions));
        OnPropertyChanged(nameof(SelectedLanguage));
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(CurrentPageTitle));
        RaiseAllPropertiesChanged();
    }

    private void RaiseNavigationState()
    {
        OnPropertyChanged(nameof(FeatureUnlocked));
        OnPropertyChanged(nameof(IsHostingOnline));
        OnPropertyChanged(nameof(IsHostingLan));
        OnPropertyChanged(nameof(IsHosting));
        OnPropertyChanged(nameof(HasJoinedRoom));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowCloseRoom));
        OnPropertyChanged(nameof(ShowReturnRoomConsole));
        OnPropertyChanged(nameof(ShowReturnToStart));
        OnPropertyChanged(nameof(ShowReturnToMain));
        OnPropertyChanged(nameof(ShowBack));
        OnPropertyChanged(nameof(CurrentPageId));
        OnPropertyChanged(nameof(CurrentPageTitle));
        NavigationStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyExternalNavigationStateChanged() => RaiseNavigationState();

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _context.Runtime.AccessChanged -= OnAccessChanged;
        _context.Runtime.StatusChanged -= OnRuntimeStatusChanged;
        _context.Runtime.CleanupSuggestedChanged -= OnRuntimeStatusChanged;
        _context.Presence.Changed -= OnPresenceChanged;
        Start.Bot.PropertyChanged -= OnBotPluginChanged;
        _context.JoinedRoom.Changed -= OnSessionChanged;
        _context.LanJoinedRoom.Changed -= OnSessionChanged;
        _context.RoomSession.Changed -= OnHostSessionChanged;
        _context.LanSession.Changed -= OnHostSessionChanged;
        _context.Localization.LanguageChanged -= OnLanguageChanged;
        foreach (var page in _pages.Values)
        {
            try { page.Dispose(); } catch { }
        }
        _pages.Clear();
    }
}
