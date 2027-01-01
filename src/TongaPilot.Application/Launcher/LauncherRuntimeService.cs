using System.Diagnostics;
using System.Text.Json.Nodes;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>
/// Owns the local TONGA control connection and the launch/injection flow.
/// This is the UI-neutral extraction of the old MainForm runtime partials.
/// It is the single authority for feature access: only a successful local
/// RCON authentication grants access, and every RCON command re-checks it.
/// </summary>
public sealed class LauncherRuntimeService : IAsyncDisposable
{
    private const int RoutineRconPushLogIntervalSeconds = 60;
    private const int LaunchHeartbeatIntervalSeconds = 10;
    private const int LaunchSlowWarningSeconds = 90;
    private const int StableBfvObservationMilliseconds = 1000;
    private static readonly TimeSpan PendingLaunchReuseWindow = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan ControlLossGrace = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan AutoOfflineMinimumDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AutoOfflineFrontendWait = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan AutoOfflinePollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly HashSet<string> RoutineRconPushCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "clientstate", "modlist", "playerstats", "switchteam"
    };

    private readonly LauncherContext _context;
    private readonly IUserDialogService _dialogs;
    private readonly SemaphoreSlim _runtimeGate = new(1, 1);
    private readonly SemaphoreSlim _hostSettingsOperation = new(1, 1);
    private readonly object _rconLogGate = new();
    private readonly Dictionary<string, (DateTimeOffset At, int Suppressed)> _rconRoutineLogs =
        new(StringComparer.Ordinal);
    private readonly PendingLaunchRequest _pendingLaunch = new();
    private readonly ProcessExitWatcher _trackedExitWatcher = new();
    private readonly CancellationTokenSource _monitorCts = new();
    private readonly Task? _monitorTask;

    private CancellationTokenSource? _launchWaitCts;
    private DateTime _launchProgressStartedAtUtc;
    private DateTime _nextLaunchHeartbeatUtc;
    private LaunchProgressStage _launchProgressStage;
    private int _lastLaunchProgressSecond = -1;
    private bool _launchSlowWarningLogged;
    private Process? _game;
    private RconClient? _rcon;
    private int _controlPort;
    private string? _runtimeDllPath;
    private RuntimeSettingsSnapshot? _runtimeSettings;
    private RuntimeConsoleFeedback? _runtimeConsoleFeedback;
    private bool _startupCleanupSuggested;
    private bool _closing;
    private bool _featureUiShown;
    private int _runtimeSessionVersion;
    private RuntimeSessionNoticeState _noticeState;
    private bool _disposed;
    private string _gameStatusSource = "游戏: 未运行";
    private object?[] _gameStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _gameStatusSeverity = RuntimeStatusSeverity.Neutral;
    private string _rconStatusSource = "控制: 未连接";
    private object?[] _rconStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _rconStatusSeverity = RuntimeStatusSeverity.Neutral;
    private string _startStatusSource = "准备就绪。点击“启动游戏”。";
    private object?[] _startStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _startStatusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _waitingForLaunch;
    private bool _runtimeBusy;
    private bool _observedGameRunning;

    public LauncherRuntimeService(LauncherContext context, IUserDialogService dialogs, bool startMonitoring)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        if (!string.IsNullOrWhiteSpace(context.Settings.TongaDllPath))
            _runtimeDllPath = context.Paths.FindConfiguredRuntimeDll(
                context.Settings.TongaDllPath, context.Settings.TongaDllPathExplicit);
        _trackedExitWatcher.Exited += pid => _context.Dispatcher.Post(() => OnTrackedGameExited(pid));
        if (startMonitoring)
        {
            _monitorTask = MonitorLoopAsync(_monitorCts.Token);
        }
    }

    public event EventHandler<RuntimeAccessChangedEventArgs>? AccessChanged;
    public event EventHandler? StatusChanged;
    public event EventHandler? RuntimeSnapshotsChanged;
    public event EventHandler? CleanupSuggestedChanged;

    public bool IsRconAuthenticated => _rcon?.IsAuthenticated == true;
    public bool IsFeatureUiShown => _featureUiShown;
    public bool IsWaitingForLaunch => _waitingForLaunch;
    public bool IsRuntimeBusy => _runtimeBusy;
    public bool IsTrackedGameRunning
    {
        get
        {
            try { return _game is { HasExited: false }; }
            catch { return false; }
        }
    }

    public bool HasTrackedGame => _game is not null;
    public int? TrackedGamePid => _game?.Id;
    public bool IsStartupCleanupSuggested => _startupCleanupSuggested;
    public bool IsObservedGameRunning => _observedGameRunning;
    public bool RuntimeSupportsLanMode => LanRuntimeMode.RuntimeSupportsLan(
        _runtimeDllPath ?? _context.Paths.FindConfiguredRuntimeDll(
            _context.Settings.TongaDllPath, _context.Settings.TongaDllPathExplicit));
    public RuntimeSettingsSnapshot? RuntimeSettings => Volatile.Read(ref _runtimeSettings);
    public RuntimeConsoleFeedback? RuntimeConsoleFeedback => Volatile.Read(ref _runtimeConsoleFeedback);
    public string? RuntimeDllPath => _runtimeDllPath;
    public int ControlPort => _controlPort;

    public string GameStatusText => FormatStatus(_gameStatusSource, _gameStatusArgs);
    public RuntimeStatusSeverity GameStatusSeverity => _gameStatusSeverity;
    public string RconStatusText => FormatStatus(_rconStatusSource, _rconStatusArgs);
    public RuntimeStatusSeverity RconStatusSeverity => _rconStatusSeverity;
    public string StartStatusText => FormatStatus(_startStatusSource, _startStatusArgs);
    public RuntimeStatusSeverity StartStatusSeverity => _startStatusSeverity;

    public bool CanReusePendingLaunch
    {
        get
        {
            if (_pendingLaunch.Method is not { } method)
                return false;
            var configured = BfvLaunchOptions.Normalize(_context.Settings.LaunchMethod);
            return _pendingLaunch.TryBeginReuse(DateTime.UtcNow, PendingLaunchReuseWindow, out _) &&
                   method == configured;
        }
    }

    public string? PendingLaunchMethodName =>
        _pendingLaunch.Method is { } method ? LauncherLocalization.T(BfvLaunchOptions.GetDisplayName(method)) : null;

    private static string FormatStatus(string source, object?[] args) =>
        args.Length == 0 ? LauncherLocalization.T(source) : LauncherLocalization.F(source, args);

    private void RaiseStatus(Action? before = null)
    {
        before?.Invoke();
        _context.Dispatcher.Post(() => StatusChanged?.Invoke(this, EventArgs.Empty));
    }

    public void StartMonitoring()
    {
        // The monitor loop starts in the constructor when allowed. Calling this
        // simply refreshes the displayed state after the shell is ready.
        UpdateStatusLabels();
    }

    public void SetStartStatus(string source, RuntimeStatusSeverity severity = RuntimeStatusSeverity.Neutral,
        params object?[] args)
    {
        _startStatusSource = source;
        _startStatusArgs = args ?? Array.Empty<object?>();
        _startStatusSeverity = severity;
        RaiseStatus();
    }

    private void SetGameStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _gameStatusSource = source;
        _gameStatusArgs = args ?? Array.Empty<object?>();
        _gameStatusSeverity = severity;
    }

    private void SetRconStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _rconStatusSource = source;
        _rconStatusArgs = args ?? Array.Empty<object?>();
        _rconStatusSeverity = severity;
    }

    private void SuggestStartupCleanup()
    {
        if (_startupCleanupSuggested)
            return;
        _startupCleanupSuggested = true;
        _context.Dispatcher.Post(() => CleanupSuggestedChanged?.Invoke(this, EventArgs.Empty));
    }

    private void ClearStartupCleanupSuggestion()
    {
        if (!_startupCleanupSuggested)
            return;
        _startupCleanupSuggested = false;
        _context.Dispatcher.Post(() => CleanupSuggestedChanged?.Invoke(this, EventArgs.Empty));
    }

    public async Task<bool> EnsureRuntimeAsync(string? launchArguments = null)
    {
        if (_closing)
            return false;
        if (_rcon?.IsAuthenticated == true)
        {
            SetFeatureUi(true);
            return true;
        }

        try
        {
            await _runtimeGate.WaitAsync(_context.Lifetime).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        _runtimeBusy = true;
        RaiseStatus(() => SetStartStatus("正在检查 BFV、Tonga.dll 与 EAAC 状态...", RuntimeStatusSeverity.Info));
        try
        {
            if (_closing)
                return false;
            if (_rcon?.IsAuthenticated == true)
            {
                SetFeatureUi(true);
                return true;
            }

            if (!await EnsureForcedOfflineRuntimeAsync().ConfigureAwait(true))
                return false;

            MarkRuntimeSessionEndedSilently();
            _context.Log.Info("Starting/attaching the TONGA runtime...");
            var eaacActive = BfvLocator.IsEaacActive();
            var running = BfvLocator.FindRunning();
            Process? process = null;
            var waitForLaunchedGame = false;
            int? existingPort = null;

            if (running is not null)
            {
                try { process = Process.GetProcessById(running.Pid); } catch { }
                if (!string.IsNullOrWhiteSpace(running.Path))
                {
                    _context.Settings.BfvPath = running.Path;
                    _context.SaveSettings();
                }
                _context.Log.Info($"BFV is already running (PID {running.Pid}, Tonga.dll={DescribeTongaState(running.TongaModuleState)}, EAAC={eaacActive}).");
                ResolvePendingLaunch("BFV is already running");
            }

            if (process is null)
            {
                if (!await ResolveGamePathForLaunchAsync().ConfigureAwait(true))
                    return false;
                if (!EnsureRuntimeDllPath())
                    return false;

                var installKind = BfvLocator.DetectInstallKind(_context.Settings.BfvPath);
                var configuredMethod = BfvLaunchOptions.Normalize(_context.Settings.LaunchMethod);
                var launchMethod = BfvLaunchOptions.ResolveForSettings(configuredMethod, installKind,
                    _context.Settings.CustomLaunchUri);
                if (launchMethod != configuredMethod && configuredMethod == BfvLaunchMethod.Steam &&
                    installKind is BfvInstallKind.Ea or BfvInstallKind.Epic)
                    _context.Log.Info(installKind == BfvInstallKind.Epic
                        ? "Detected an Epic-installed BFV; using the EA launch method for the Steam default."
                        : "Detected an EA-installed BFV; using the EA launch method for the Steam default.");

                var now = DateTime.UtcNow;
                var pendingWithinWindow = _pendingLaunch.TryBeginReuse(now, PendingLaunchReuseWindow, out var pendingAge);
                var pendingMatches = pendingWithinWindow &&
                                     _pendingLaunch.Method == launchMethod &&
                                     string.Equals(_pendingLaunch.LaunchArguments, launchArguments,
                                         StringComparison.Ordinal);
                if (pendingWithinWindow && !pendingMatches)
                {
                    _context.Log.Warn("Refusing to issue a launch request while a different Steam/EA launch is still pending.");
                    await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                        LauncherLocalization.T("上一次启动请求的启动方式或 MOD 数据目录不同，请继续等待，或等待请求过期后再启动。"),
                        UserMessageKind.Warning).ConfigureAwait(true);
                    return false;
                }

                var reusePending = pendingMatches;
                if (reusePending)
                {
                    _context.Log.Info($"Reusing the pending {BfvLaunchOptions.GetDisplayName(launchMethod)} launch request from {pendingAge.TotalSeconds:0}s ago; not issuing another protocol launch request.");
                }
                else if (_pendingLaunch.HasPending)
                {
                    _context.Log.Info("The pending Steam/EA launch request exceeded the reuse window or its method changed; issuing a new request.");
                    _pendingLaunch.Clear();
                }

                if (!EnsureRconPasswordForLaunch())
                    return false;

                var disable = EaacBypass.Disable(_context.Settings.BfvPath);
                _context.Log.Info(disable.Message);
                if (!disable.UsableForLaunch)
                {
                    _context.Log.Error("Could not disable EAAC: " + disable.Message);
                    await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                        LauncherLocalization.T("无法准备游戏环境。\n\n请完全退出 BFV 和 EAAC，或以管理员身份运行启动器后重试。"),
                        UserMessageKind.Error).ConfigureAwait(true);
                    return false;
                }

                try
                {
                    if (!reusePending)
                    {
                        var method = launchMethod;
                        await Task.Run(() => BfvProcessLauncher.Start(
                            method, _context.Settings.CustomLaunchUri, launchArguments)).ConfigureAwait(true);
                        _pendingLaunch.RecordRequested(DateTime.UtcNow, method, launchArguments);
                        _context.Log.Info($"Requested BFV launch through {BfvLaunchOptions.GetDisplayName(method)}" +
                                          (string.IsNullOrWhiteSpace(launchArguments)
                                              ? "."
                                              : " with launch arguments."));
                    }
                    waitForLaunchedGame = true;
                    process = null;
                    SetTrackedGame(null);
                    BeginLaunchProgress(LaunchProgressStage.WaitingForSteam,
                        _pendingLaunch.RequestedAtUtc ?? DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    _context.Log.Error($"Could not start BFV through {DisplayLaunchMethod(launchMethod)}: {ex.Message}");
                    SuggestStartupCleanup();
                    RestoreEaac("Game launch request failed", showError: false);
                    var failureMessage = launchMethod switch
                    {
                        BfvLaunchMethod.Steam => LauncherLocalization.T("无法通过 Steam 启动游戏。\n\n请确认 Steam 已安装并已登录，然后重试。"),
                        BfvLaunchMethod.Ea => LauncherLocalization.T("无法通过 EA 启动游戏。\n\n请确认 EA App 已安装并已登录，然后重试。"),
                        _ => LauncherLocalization.F("无法通过 {0} 启动游戏。\n\n请确认自定义 URI 和对应的协议处理程序后重试。",
                            DisplayLaunchMethod(launchMethod))
                    };
                    await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"), failureMessage,
                        UserMessageKind.Error).ConfigureAwait(true);
                    return false;
                }
            }
            else
            {
                SetTrackedGame(process);
            }

            if (waitForLaunchedGame)
            {
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
                _launchWaitCts = waitCts;
                SetLaunchWaiting(true);
                try
                {
                    var launchInjection = await WaitForLaunchedGameInjectionAsync(waitCts.Token).ConfigureAwait(true);
                    process = launchInjection.Process;
                    SetTrackedGame(process);
                    if (launchInjection.Canceled || _closing)
                    {
                        if (!_closing)
                        {
                            _context.Log.Info("Stopped waiting for BFV/Tonga.dll at the user's request.");
                            RestoreEaac("Launch wait canceled", showError: true);
                        }
                        return false;
                    }
                    if (process is null)
                        return false;
                    if (launchInjection.AlreadyLoaded)
                    {
                        _context.Log.Info("Tonga.dll is already loaded in BFV.");
                        RestoreEaac("Tonga.dll was already loaded", showError: true);
                    }
                    else
                    {
                        _context.Log.Info("Tonga.dll injected into BFV.");
                        RestoreEaac("Tonga.dll injected", showError: true);
                    }
                }
                finally
                {
                    _launchWaitCts = null;
                    SetLaunchWaiting(false);
                }
            }
            else
            {
                if (process is null)
                    return false;
                var moduleState = BfvLocator.GetTongaModuleState(process);
                if (moduleState == TongaModuleState.Loaded)
                {
                    _context.Log.Info("Tonga.dll is already loaded in BFV; checking existing TONGA control listener.");
                    existingPort = FindExistingControlPort(process.Id);
                    if (existingPort is null)
                    {
                        RestoreEaac("Tonga.dll loaded but TONGA control listener is unavailable", showError: true);
                        _context.Log.Warn("Tonga.dll is loaded in BFV, but no TONGA control listener is running. The runtime must be restarted after its last control connection closes.");
                        await ShowControlConnectionClosedMessageAsync().ConfigureAwait(true);
                        return false;
                    }
                    _context.Log.Info($"Existing TONGA control listener found on port {existingPort.Value}; skipping injection.");
                    if (!await EnsureRconPasswordForExistingRuntimeAsync().ConfigureAwait(true))
                        return false;
                    RestoreEaac("Tonga.dll was already loaded", showError: true);
                }
                else if (moduleState == TongaModuleState.Unknown)
                {
                    _context.Log.Warn("BFV's module list is not readable (Tonga.dll state is Unknown).");
                    existingPort = FindExistingControlPort(process.Id);
                    if (existingPort is null)
                    {
                        await ShowRunningGameNotReadyMessageAsync(moduleState, BfvLocator.IsEaacActive()).ConfigureAwait(true);
                        return false;
                    }
                    _context.Log.Info($"Existing TONGA control listener found on port {existingPort.Value}; skipping injection.");
                    if (!await EnsureRconPasswordForExistingRuntimeAsync().ConfigureAwait(true))
                        return false;
                    RestoreEaac("Existing TONGA control listener found", showError: true);
                }
                else
                {
                    if (BfvLocator.IsEaacActive())
                    {
                        await ShowRunningGameNotReadyMessageAsync(moduleState, true).ConfigureAwait(true);
                        return false;
                    }
                    if (!EnsureRconPasswordForLaunch())
                        return false;
                    if (!EnsureRuntimeDllPath())
                        return false;
                    var injection = await Task.Run(() => DllInjector.EnsureInjected(process, _runtimeDllPath!)).ConfigureAwait(true);
                    if (!injection.Succeeded)
                    {
                        _context.Log.Error($"Injection failed: {injection.Outcome}: {injection.Message}");
                        SuggestStartupCleanup();
                        await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                            LauncherLocalization.T("无法连接游戏。\n\n请完全退出 BFV 和 EAAC，或以管理员身份运行启动器后重试。"),
                            UserMessageKind.Error).ConfigureAwait(true);
                        return false;
                    }
                    _context.Log.Info("Tonga.dll injected into BFV.");
                    RestoreEaac("Tonga.dll injected", showError: true);
                }
            }

            if (process is null)
                return false;

            if (_launchProgressStage == LaunchProgressStage.None)
                BeginLaunchProgress(LaunchProgressStage.WaitingForControl, DateTime.UtcNow);
            else
                SetLaunchProgressStage(LaunchProgressStage.WaitingForControl);

            if (HasProcessExited(process))
            {
                _context.Log.Error("BFV exited before the TONGA runtime could be attached.");
                SuggestStartupCleanup();
                await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                    LauncherLocalization.T("游戏已退出。\n\n请重新启动游戏。"), UserMessageKind.Error).ConfigureAwait(true);
                return false;
            }

            var port = existingPort ?? await WaitForControlPortAsync(process.Id, _context.Lifetime).ConfigureAwait(true);
            if (port is null)
            {
                _context.Log.Error("The TONGA remote-control port was not discovered within 30 seconds.");
                SuggestStartupCleanup();
                await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                    LauncherLocalization.T("未找到游戏控制端口。\n\n请重启 BFV 后重试。"), UserMessageKind.Error).ConfigureAwait(true);
                return false;
            }

            _controlPort = port.Value;
            if (!await ConnectRconAsync(process.Id, port.Value).ConfigureAwait(true))
            {
                SuggestStartupCleanup();
                return false;
            }

            SetFeatureUi(true);
            _context.Log.Info("TONGA runtime is ready; feature pages unlocked.");
            SetStartStatus("已连接 TONGA 运行时。", RuntimeStatusSeverity.Success);
            return true;
        }
        catch (OperationCanceledException) when (_closing)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (_closing)
            {
                _context.Log.Info("Runtime attempt ended during shutdown: " + ex.Message);
                return false;
            }
            _context.Log.Error("Runtime connection failed: " + ex.Message);
            SuggestStartupCleanup();
            await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
                LauncherLocalization.T("连接游戏失败。\n\n请确认 BFV 正在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
            return false;
        }
        finally
        {
            EndLaunchProgress();
            _runtimeBusy = false;
            UpdateStatusLabels();
            _runtimeGate.Release();
        }
    }

    private static string DisplayLaunchMethod(BfvLaunchMethod method) =>
        method switch
        {
            BfvLaunchMethod.Steam => LauncherLocalization.T("Steam"),
            BfvLaunchMethod.Ea => LauncherLocalization.T("EA"),
            _ => LauncherLocalization.T("自定义")
        };

    private async Task<bool> ResolveGamePathForLaunchAsync()
    {
        var path = BfvLocator.NormalizeGamePath(_context.Settings.BfvPath) ?? BfvLocator.FindInstalled();
        if (path is null)
        {
            var picked = await _dialogs.PickFileAsync(LauncherLocalization.T("选择 bfv.exe"),
                "bfv.exe", ".exe", _context.Settings.BfvPath).ConfigureAwait(true);
            if (picked is not null)
                path = BfvLocator.NormalizeGamePath(picked);
            if (picked is not null && path is null)
            {
                await _dialogs.ShowMessageAsync(LauncherLocalization.T("BFV 路径"),
                    LauncherLocalization.T("选择的文件不是 bfv.exe，请重新选择。"), UserMessageKind.Warning).ConfigureAwait(true);
                return false;
            }
        }
        if (path is null)
        {
            await _dialogs.ShowMessageAsync(LauncherLocalization.T("BFV 路径"),
                LauncherLocalization.T("未找到 bfv.exe。\n\n请选择游戏安装目录中的 bfv.exe。"), UserMessageKind.Warning).ConfigureAwait(true);
            return false;
        }
        _context.Settings.BfvPath = path;
        _context.SaveSettings();
        return true;
    }

    private bool EnsureRuntimeDllPath()
    {
        var explicitlySelected = _context.Settings.TongaDllPathExplicit;
        var path = _context.Paths.FindConfiguredRuntimeDll(_context.Settings.TongaDllPath, explicitlySelected);
        if (path is null)
        {
            _context.Log.Warn("Tonga.dll was not found in the launcher directory or the TONGA data directory.");
            return false;
        }
        _runtimeDllPath = path;
        _context.Settings.TongaDllPath = path;
        return true;
    }

    /// <summary>
    /// Going offline after launch is mandatory. Refuse to launch or attach
    /// with a Tonga.dll build that cannot perform the native go-offline call,
    /// so the launcher never unlocks the game without the forced handshake.
    /// </summary>
    private async Task<bool> EnsureForcedOfflineRuntimeAsync()
    {
        var runtimePath = _context.Paths.FindConfiguredRuntimeDll(
            _context.Settings.TongaDllPath, _context.Settings.TongaDllPathExplicit);
        if (AutoOfflineRuntime.RuntimeSupports(runtimePath))
            return true;

        _context.Log.Warn("The selected Tonga.dll lacks the forced auto-offline runtime marker; launch/attach refused.");
        await _dialogs.ShowMessageAsync(LauncherLocalization.T("启动游戏"),
            LauncherLocalization.T("当前 Tonga.dll 不支持启动后强制离线，无法启动或连接游戏。\n\n请选择随启动器附带的 Tonga.dll，或更新运行时后重试。"),
            UserMessageKind.Error).ConfigureAwait(true);
        return false;
    }

    private bool EnsureRconPasswordForLaunch()
    {
        if (!string.IsNullOrEmpty(_context.Config.RconPassword))
            return true;
        var generated = _context.Config.EnsureRconPassword();
        try
        {
            TongaConfigStore.Save(_context.Config, _context.Paths);
            _context.Log.Info("Generated an RCON password and saved it to Tonga.cfg (value hidden).");
            return true;
        }
        catch (Exception ex)
        {
            _context.Log.Error("Could not save the generated RCON password: " + ex.Message);
            _ = _dialogs.ShowMessageAsync(LauncherLocalization.T("RCON 密码"),
                LauncherLocalization.T("无法保存配置，请检查文件权限后重试。"), UserMessageKind.Error);
            return false;
        }
    }

    private async Task<bool> EnsureRconPasswordForExistingRuntimeAsync()
    {
        if (!string.IsNullOrEmpty(_context.Config.RconPassword))
            return true;
        var latestLog = TongaLogReader.FindLatestLog(_context.Paths);
        if (TongaLogReader.TryReadGeneratedRconPassword(latestLog, out var generated))
        {
            _context.Config.RconPassword = generated;
            try
            {
                TongaConfigStore.Save(_context.Config, _context.Paths);
                _context.Log.Info("Recovered the runtime-generated RCON password from the TONGA log and saved it to Tonga.cfg (value hidden).");
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Could not save recovered RCON password: " + ex.Message);
            }
            return true;
        }
        await _dialogs.ShowMessageAsync(LauncherLocalization.T("RCON 密码"),
            LauncherLocalization.T("没有可用的 RCON 密码。\n\n请在“设置与诊断”中填写密码后重试。"),
            UserMessageKind.Warning).ConfigureAwait(true);
        return false;
    }

    private void ResolvePendingLaunch(string reason)
    {
        if (!_pendingLaunch.HasPending)
            return;
        _pendingLaunch.Clear();
        _context.Log.Info("Pending Steam/EA launch request resolved: " + reason + ".");
    }

    private enum LaunchProgressStage
    {
        None,
        WaitingForSteam,
        WaitingForGameInitialization,
        WaitingForControl
    }

    private void BeginLaunchProgress(LaunchProgressStage stage, DateTime startedAtUtc)
    {
        _launchProgressStartedAtUtc = startedAtUtc;
        _launchProgressStage = LaunchProgressStage.None;
        _lastLaunchProgressSecond = -1;
        _launchSlowWarningLogged = false;
        _nextLaunchHeartbeatUtc = DateTime.UtcNow.AddSeconds(LaunchHeartbeatIntervalSeconds);
        SetLaunchProgressStage(stage);
    }

    private void EndLaunchProgress()
    {
        _launchProgressStage = LaunchProgressStage.None;
        _lastLaunchProgressSecond = -1;
        if (!_closing)
            UpdateStartPageState();
    }

    private void SetLaunchProgressStage(LaunchProgressStage stage)
    {
        if (stage == LaunchProgressStage.None)
        {
            EndLaunchProgress();
            return;
        }
        var changed = stage != _launchProgressStage;
        if (changed)
        {
            _launchProgressStage = stage;
            _lastLaunchProgressSecond = -1;
            _context.Log.Info("Launch stage: " + DescribeLaunchStage(stage) + ".");
        }
        UpdateLaunchProgress(force: changed);
    }

    private void UpdateLaunchProgress(bool force = false)
    {
        if (_launchProgressStage == LaunchProgressStage.None)
            return;
        var now = DateTime.UtcNow;
        var elapsed = now - _launchProgressStartedAtUtc;
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        var elapsedSeconds = (int)elapsed.TotalSeconds;
        if (now >= _nextLaunchHeartbeatUtc)
        {
            _nextLaunchHeartbeatUtc = now.AddSeconds(LaunchHeartbeatIntervalSeconds);
            _context.Log.Info($"Launch progress: {DescribeLaunchStage(_launchProgressStage)}; elapsed {elapsedSeconds}s.");
        }
        if (!force && elapsedSeconds == _lastLaunchProgressSecond)
            return;
        _lastLaunchProgressSecond = elapsedSeconds;
        var slow = elapsedSeconds >= LaunchSlowWarningSeconds;
        if (slow && !_launchSlowWarningLogged)
        {
            _launchSlowWarningLogged = true;
            _context.Log.Warn($"Launch is still in stage '{DescribeLaunchStage(_launchProgressStage)}' after {elapsedSeconds}s; check the Steam/EA launch chain and sign-in state if it persists.");
            SuggestStartupCleanup();
        }
        var suffix = slow ? "；长时间无进展时请检查 Steam/EA 启动链和登录状态" : string.Empty;
        var source = _launchProgressStage switch
        {
            LaunchProgressStage.WaitingForGameInitialization => "等待 BFV 初始化" + suffix,
            LaunchProgressStage.WaitingForControl => "等待控制端口/RCON 认证" + suffix,
            _ => "等待 Steam/EA 拉起 BFV" + suffix
        };
        SetStartStatus(source, slow ? RuntimeStatusSeverity.Warning : RuntimeStatusSeverity.Info);
    }

    private static string DescribeLaunchStage(LaunchProgressStage stage) => stage switch
    {
        LaunchProgressStage.WaitingForSteam => "waiting for Steam/EA to start BFV",
        LaunchProgressStage.WaitingForGameInitialization => "waiting for BFV initialization",
        LaunchProgressStage.WaitingForControl => "waiting for control port/RCON authentication",
        _ => "idle"
    };

    public void CancelLaunchWait()
    {
        var cts = _launchWaitCts;
        if (cts is null || cts.IsCancellationRequested)
            return;
        _context.Log.Info("Cancel requested while waiting for BFV and Tonga.dll injection; a still-pending Steam/EA launch request remains reusable on the next start attempt.");
        SuggestStartupCleanup();
        SetStartStatus("正在取消等待并恢复 EAAC...", RuntimeStatusSeverity.Warning);
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void SetLaunchWaiting(bool waiting)
    {
        _waitingForLaunch = waiting;
        RaiseStatus();
    }

    private async Task<(Process? Process, bool AlreadyLoaded, bool Canceled)> WaitForLaunchedGameInjectionAsync(
        CancellationToken cancellationToken)
    {
        var nextInjectionAttempt = DateTime.MinValue;
        var nextFailureLog = DateTime.MinValue;
        var loggedReadyPid = -1;
        var candidateFirstSeenUtc = new Dictionary<int, DateTime>();
        while (true)
        {
            if (_closing || cancellationToken.IsCancellationRequested)
                return (null, false, true);
            var now = DateTime.UtcNow;
            var runningGames = BfvLocator.FindAllRunning();
            Process? readyGame = null;
            var observedCandidates = new HashSet<int>();
            var stableBfvSeen = false;
            foreach (var running in runningGames)
            {
                if (running.TongaModuleState == TongaModuleState.Loaded)
                {
                    try
                    {
                        var loadedGame = Process.GetProcessById(running.Pid);
                        _context.Log.Info($"Tonga.dll is already loaded in BFV (PID {running.Pid}).");
                        ResolvePendingLaunch("Tonga.dll is already loaded");
                        return (loadedGame, true, false);
                    }
                    catch { continue; }
                }
                if (running.InjectionReady)
                {
                    try { readyGame = Process.GetProcessById(running.Pid); } catch { }
                    if (readyGame is not null)
                        break;
                    continue;
                }
                observedCandidates.Add(running.Pid);
                if (!candidateFirstSeenUtc.TryGetValue(running.Pid, out var firstSeenUtc))
                {
                    firstSeenUtc = now;
                    candidateFirstSeenUtc[running.Pid] = now;
                }
                if ((now - firstSeenUtc).TotalMilliseconds >= StableBfvObservationMilliseconds)
                    stableBfvSeen = true;
            }
            if (readyGame is null)
            {
                foreach (var pid in candidateFirstSeenUtc.Keys.Where(pid => !observedCandidates.Contains(pid)).ToList())
                    candidateFirstSeenUtc.Remove(pid);
            }
            if (readyGame is not null)
            {
                SetLaunchProgressStage(LaunchProgressStage.WaitingForGameInitialization);
                ResolvePendingLaunch("BFV process with " + BfvLocator.InjectionReadyModuleName + " is present");
                if (loggedReadyPid != readyGame.Id)
                {
                    loggedReadyPid = readyGame.Id;
                    _context.Log.Info($"{BfvLocator.InjectionReadyModuleName} is loaded (PID {readyGame.Id}); attempting Tonga.dll injection.");
                }
                if (DateTime.UtcNow >= nextInjectionAttempt)
                {
                    try
                    {
                        var injection = DllInjector.EnsureInjected(readyGame, _runtimeDllPath!);
                        if (injection.Succeeded)
                        {
                            _context.Log.Info($"Tonga.dll injected into BFV (PID {readyGame.Id}).");
                            return (readyGame, false, false);
                        }
                        if (DateTime.UtcNow >= nextFailureLog)
                        {
                            _context.Log.Warn($"Tonga.dll injection attempt failed (PID {readyGame.Id}, {injection.Outcome}): {injection.Message}");
                            nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                            SetStartStatus("Tonga.dll 注入暂未成功，正在重试...", RuntimeStatusSeverity.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (DateTime.UtcNow >= nextFailureLog)
                        {
                            _context.Log.Warn($"Tonga.dll injection attempt failed (PID {readyGame.Id}): {ex.Message}");
                            nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                            SetStartStatus("Tonga.dll 注入暂未成功，正在重试...", RuntimeStatusSeverity.Warning);
                        }
                    }
                    nextInjectionAttempt = DateTime.UtcNow.AddMilliseconds(500);
                }
                readyGame.Dispose();
                readyGame = null;
                UpdateLaunchProgress();
            }
            else
            {
                SetLaunchProgressStage(stableBfvSeen
                    ? LaunchProgressStage.WaitingForGameInitialization
                    : LaunchProgressStage.WaitingForSteam);
                if (stableBfvSeen)
                    ResolvePendingLaunch("BFV process is initializing");
                UpdateLaunchProgress();
            }
            try
            {
                await Task.Delay(200, cancellationToken).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return (null, false, true);
            }
        }
    }

    private static string DescribeTongaState(TongaModuleState state) => state switch
    {
        TongaModuleState.Loaded => "Loaded",
        TongaModuleState.NotLoaded => "NotLoaded",
        _ => "Unknown"
    };

    private async Task ShowRunningGameNotReadyMessageAsync(TongaModuleState state, bool eaacActive)
    {
        _context.Log.Error($"Running BFV is not ready for TONGA: Tonga.dll state={DescribeTongaState(state)}, EAAC={eaacActive}.");
        SuggestStartupCleanup();
        await _dialogs.ShowMessageAsync(LauncherLocalization.T("需要先退出 BFV"),
            LauncherLocalization.T("BFV 正在运行，但还没有准备好。\n\n请完全退出 BFV 后，再回到启动页点击“启动游戏”。"),
            UserMessageKind.Warning).ConfigureAwait(true);
    }

    private async Task ShowControlConnectionClosedMessageAsync()
    {
        SuggestStartupCleanup();
        await _dialogs.ShowMessageAsync(LauncherLocalization.T("需要重启 BFV"),
            LauncherLocalization.T("BFV 正在运行并加载了 Tonga.dll，但 TONGA 本地控制连接已关闭。\n\n关闭启动器或断开控制连接会使最后一个控制连接断开；TONGA 随后停止本地控制监听。请完全退出 BFV 后重新启动游戏。"),
            UserMessageKind.Warning).ConfigureAwait(true);
    }

    private int? FindExistingControlPort(int pid)
    {
        var listeners = TcpListenerTable.GetListeningPorts(pid);
        var forced = _context.Settings.ControlPort;
        if (forced > 0 && listeners.Contains(forced))
            return forced;
        var logPort = TongaLogReader.ReadRemoteControlPort(TongaLogReader.FindLatestLog(_context.Paths));
        if (logPort is not null && listeners.Contains(logPort.Value))
            return logPort;
        var configPort = _context.Config.TryGetLanEndpointPort();
        if (configPort is not null && listeners.Contains(configPort.Value))
            return configPort;
        return listeners.Count == 1 ? listeners[0] : null;
    }

    private static bool HasProcessExited(Process process)
    {
        try { return process.HasExited; } catch { return true; }
    }

    private async Task<int?> WaitForControlPortAsync(int pid, CancellationToken cancellationToken)
    {
        var forced = _context.Settings.ControlPort;
        if (forced > 0)
        {
            _context.Log.Info($"Using configured control port {forced}.");
            return forced;
        }
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        string? latestLogPath = null;
        DateTime latestLogWriteUtc = DateTime.MinValue;
        long latestLogLength = -1;
        int? latestLogPort = null;
        var nextLogRefreshUtc = DateTime.MinValue;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateLaunchProgress();
            var listeners = TcpListenerTable.GetListeningPorts(pid);
            var configPort = _context.Config.TryGetLanEndpointPort();
            if (DateTime.UtcNow >= nextLogRefreshUtc)
            {
                nextLogRefreshUtc = DateTime.UtcNow.AddSeconds(2);
                var latest = TongaLogReader.FindLatestLog(_context.Paths);
                if (!string.Equals(latest, latestLogPath, StringComparison.OrdinalIgnoreCase))
                {
                    latestLogPath = latest;
                    latestLogWriteUtc = DateTime.MinValue;
                    latestLogLength = -1;
                    latestLogPort = null;
                }
            }
            if (!string.IsNullOrEmpty(latestLogPath))
            {
                try
                {
                    var info = new FileInfo(latestLogPath);
                    if (info.Exists && (info.LastWriteTimeUtc != latestLogWriteUtc || info.Length != latestLogLength))
                    {
                        latestLogWriteUtc = info.LastWriteTimeUtc;
                        latestLogLength = info.Length;
                        latestLogPort = TongaLogReader.ReadRemoteControlPort(latestLogPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            if (latestLogPort is not null && listeners.Contains(latestLogPort.Value))
                return latestLogPort;
            if (configPort is not null && listeners.Contains(configPort.Value))
                return configPort;
            if (listeners.Count == 1)
                return listeners[0];
            await Task.Delay(300, cancellationToken).ConfigureAwait(true);
        }
        return null;
    }

    private async Task<bool> ConnectRconAsync(int pid, int port)
    {
        if (_rcon is not null)
        {
            var old = _rcon;
            _rcon = null;
            MarkRuntimeSessionEndedSilently();
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            try { await old.DisposeAsync().ConfigureAwait(true); } catch { }
        }
        var host = string.IsNullOrWhiteSpace(_context.Settings.ControlHost) ? "127.0.0.1" : _context.Settings.ControlHost.Trim();
        var authTimeoutSeconds = Math.Clamp(_context.Settings.RconAuthTimeoutSeconds,
            LauncherSettings.MinRconAuthTimeoutSeconds, LauncherSettings.MaxRconAuthTimeoutSeconds);
        try
        {
            _context.RoomRoster.Clear();
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            var rcon = await RconClient.ConnectAsync(host, port, _context.Config.RconPassword, _context.Lifetime,
                authTimeout: TimeSpan.FromSeconds(authTimeoutSeconds),
                messageHandler: OnRconMessage).ConfigureAwait(true);
            _rcon = rcon;
            BeginRuntimeSession();
            ScheduleAutoOfflineRequest();
            rcon.Notice += notice =>
            {
                if (!_closing)
                    _context.Log.Info("RCON: " + notice);
            };
            rcon.Disconnected += reason =>
            {
                if (!_closing)
                    _context.Dispatcher.Post(() => _ = HandleRconDisconnectedAsync(rcon, reason));
            };
            _context.Log.Info($"RCON authenticated on {host}:{port}.");
            UpdateStatusLabels();
            return true;
        }
        catch (RconAuthenticationException ex)
        {
            _context.Log.Error("RCON authentication failed: " + ex.Message);
            await _dialogs.ShowMessageAsync(LauncherLocalization.T("RCON 认证失败"),
                LauncherLocalization.T("连接被拒绝。\n\n请确认 RCON 密码与当前游戏一致，必要时重启游戏后重试。"),
                UserMessageKind.Error).ConfigureAwait(true);
            return false;
        }
        catch (OperationCanceledException) when (_closing)
        {
            return false;
        }
        catch (Exception ex)
        {
            _context.Log.Error("RCON connection failed: " + ex.Message);
            await _dialogs.ShowMessageAsync(LauncherLocalization.T("TONGA 控制连接"),
                LauncherLocalization.T("连接游戏失败。\n\n请确认 BFV 正在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
            return false;
        }
    }

    private void OnRconMessage(RconMessage message)
    {
        if (_closing)
            return;
        if (RuntimeSettingsSnapshot.TryCreate(message, out var snapshot))
        {
            Volatile.Write(ref _runtimeSettings, snapshot);
            _context.Dispatcher.Post(() => RuntimeSnapshotsChanged?.Invoke(this, EventArgs.Empty));
        }
        if (RuntimeConsoleFeedback.TryCreate(message, out var feedback))
        {
            Volatile.Write(ref _runtimeConsoleFeedback, feedback);
            _context.Dispatcher.Post(() => RuntimeSnapshotsChanged?.Invoke(this, EventArgs.Empty));
        }
        _context.RoomRoster.Apply(message);
        LogRconReceivedMessage(message);
    }

    private bool HasActiveRoomSession =>
        _context.IsHosting || _context.JoinedRoom.Current is not null || _context.LanJoinedRoom.Current is not null;

    /// <summary>
    /// Request the mandatory native TONGA go-offline call after the game has
    /// had time to reach its front-end. The marker is sent over the launcher's
    /// existing authenticated connection. The runtime is checked for the hook
    /// before launch/attach, so unsupported builds never reach this point.
    /// </summary>
    private void ScheduleAutoOfflineRequest()
    {
        if (_closing)
            return;
        _ = RequestAutoOfflineAsync(_runtimeSessionVersion);
    }

    private async Task RequestAutoOfflineAsync(int sessionVersion)
    {
        var token = _context.Lifetime;
        try
        {
            var started = DateTime.UtcNow;
            var frontendDeadline = started + AutoOfflineFrontendWait;
            while (DateTime.UtcNow < frontendDeadline &&
                   sessionVersion == _runtimeSessionVersion &&
                   IsRconAuthenticated &&
                   !HasActiveRoomSession)
            {
                if (AutoOfflineRuntime.IsFrontendLevel(_context.RoomRoster.CurrentLevel))
                    break;
                await Task.Delay(AutoOfflinePollInterval, token).ConfigureAwait(true);
            }
            if (sessionVersion != _runtimeSessionVersion || !IsRconAuthenticated || HasActiveRoomSession)
                return;

            var minimum = started + AutoOfflineMinimumDelay;
            if (DateTime.UtcNow < minimum)
                await Task.Delay(minimum - DateTime.UtcNow, token).ConfigureAwait(true);
            if (sessionVersion != _runtimeSessionVersion || !IsRconAuthenticated || HasActiveRoomSession)
                return;

            await SendRconAsync(RconCommands.KeepAlive(requestAutoOffline: true), token).ConfigureAwait(true);
            _context.Log.Info("Requested automatic TONGA offline mode for this runtime session.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!_closing)
                _context.Log.Warn("Automatic offline request failed: " + ex.Message);
        }
    }

    private void LogRconReceivedMessage(RconMessage message)
    {
        var summary = message.Summary;
        var command = message.Command;
        if (string.IsNullOrEmpty(command) || !RoutineRconPushCommands.Contains(command))
        {
            _context.Log.Info("RCON << " + summary);
            return;
        }
        var now = DateTimeOffset.UtcNow;
        int suppressed;
        lock (_rconLogGate)
        {
            _rconRoutineLogs.TryGetValue(summary, out var previous);
            if (now - previous.At < TimeSpan.FromSeconds(RoutineRconPushLogIntervalSeconds))
            {
                _rconRoutineLogs[summary] = (previous.At, previous.Suppressed + 1);
                return;
            }
            suppressed = previous.Suppressed;
            _rconRoutineLogs[summary] = (now, 0);
        }
        var suffix = suppressed > 0 ? $" (+{suppressed} repeated push message(s) suppressed)" : string.Empty;
        _context.Log.Info("RCON << " + summary + suffix);
    }

    public async Task SendRconAsync(JsonObject command, CancellationToken cancellationToken = default)
    {
        var rcon = _rcon;
        if (rcon is null || !rcon.IsAuthenticated)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        var token = cancellationToken == default ? _context.Lifetime : cancellationToken;
        if (!await _hostSettingsOperation.WaitAsync(0, token).ConfigureAwait(true))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            await rcon.SendAsync(command, token).ConfigureAwait(true);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    public async Task<HostStartResult> StartHostAsync(HostSettings host, ServerSettingsProfile rules,
        Action? beforeServer = null)
    {
        var rcon = _rcon;
        if (rcon?.IsAuthenticated != true)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        if (!await _hostSettingsOperation.WaitAsync(0, _context.Lifetime).ConfigureAwait(true))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            return await HostStartSequence.RunAsync(host, rules, _context.SaveServerSettingsProfile,
                (profile, token) => rcon.ApplyServerRulesAsync(profile, token), rcon.SendAsync, beforeServer,
                _context.Lifetime).ConfigureAwait(true);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    public async Task ApplyServerRulesAsync(ServerSettingsProfile rules)
    {
        var rcon = _rcon;
        if (rcon?.IsAuthenticated != true)
            throw new InvalidOperationException("The TONGA control connection is not authenticated.");
        if (!await _hostSettingsOperation.WaitAsync(0, _context.Lifetime).ConfigureAwait(true))
            throw new InvalidOperationException("A room or server rules operation is already in progress.");
        try
        {
            await rcon.ApplyServerRulesAsync(rules, _context.Lifetime).ConfigureAwait(true);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    public async Task TryReturnGameToLobbyAsync()
    {
        var rcon = _rcon;
        if (rcon is null || !rcon.IsAuthenticated)
            return;
        if (!await _hostSettingsOperation.WaitAsync(TimeSpan.FromSeconds(5), _context.Lifetime))
        {
            _context.Log.Warn("Return-to-lobby request skipped because another room operation is in progress.");
            return;
        }
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                Volatile.Write(ref _runtimeConsoleFeedback, null);
                await rcon.SendAsync(RconCommands.ReturnToLobby(), _context.Lifetime);
                await Task.Delay(350, _context.Lifetime).ConfigureAwait(true);
                if (Volatile.Read(ref _runtimeConsoleFeedback) is { IsError: true })
                {
                    Volatile.Write(ref _runtimeConsoleFeedback, null);
                    await rcon.SendAsync(RconCommands.ReturnToLobbyKeyValue(), _context.Lifetime);
                    await Task.Delay(350, _context.Lifetime).ConfigureAwait(true);
                }
            }
            _context.Log.Info("Requested BFV return to lobby and repeated the command for confirmation.");
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Could not request BFV return to lobby: " + ex.Message);
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        MarkRuntimeSessionEndedSilently();
        var rcon = _rcon;
        _rcon = null;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        if (rcon is not null)
        {
            try { await rcon.DisposeAsync().ConfigureAwait(true); } catch { }
        }
        _controlPort = 0;
        _context.RoomRoster.Clear();
        RestoreEaac("Manual disconnect", showError: false);
        _context.ClearSessions();
        SetFeatureUi(false);
        _context.Log.Info("Disconnected the local TONGA control connection.");
        UpdateStatusLabels();
    }

    /// <summary>
    /// Closes only the BFV process tracked by this launcher instance after the
    /// user explicitly confirmed closing the game on exit or return to start.
    /// Never enumerates other processes.
    /// </summary>
    public async Task<BfvShutdownResult> ShutdownTrackedGameAsync()
    {
        var game = _game;
        if (game is null)
            return new BfvShutdownResult(BfvShutdownOutcome.AlreadyExited);
        var captured = BfvGameShutdown.TryCapture(game, out var error);
        if (captured is null)
            return new BfvShutdownResult(BfvShutdownOutcome.Failed, error);
        MarkRuntimeSessionEndedSilently();
        var result = await BfvGameShutdown.CloseAsync(captured, cancellationToken: _context.Lifetime).ConfigureAwait(true);
        if (result.Succeeded)
            HandleSilentGameExit();
        return result;
    }

    /// <summary>
    /// Waits until the tracked game and any remaining bfv.exe process observed
    /// by the launcher have exited after a confirmed close. It never requests
    /// another close or terminates processes; pages that require a fully
    /// exited game call this before opening.
    /// </summary>
    public async Task<bool> WaitForGameExitAsync(
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        var exited = await BfvProcessExitWait.WaitAsync(
            () => IsTrackedGameRunning || BfvLocator.FindRunning() is not null,
            timeout,
            pollInterval,
            cancellationToken).ConfigureAwait(true);
        UpdateStatusLabels();
        return exited;
    }

    public async Task ReturnToStartAsync()
    {
        MarkRuntimeSessionEndedSilently();
        var rcon = _rcon;
        _rcon = null;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        if (rcon is not null)
        {
            try { await rcon.DisposeAsync().ConfigureAwait(true); } catch { }
        }
        _controlPort = 0;
        _context.ClearSessions();
        RestoreEaac("Return to start page", showError: false);
        SetFeatureUi(false);
        _context.Log.Info("Returned to the start page and locked feature access.");
        UpdateStatusLabels();
    }

    public async Task<bool> CleanupBackgroundProcessesAsync()
    {
        CancelLaunchWait();
        try
        {
            await _runtimeGate.WaitAsync(_context.Lifetime).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return false; }
        _runtimeBusy = true;
        try
        {
            await DisconnectForCleanupAsync().ConfigureAwait(true);
            RestoreEaac("Background cleanup", showError: false);
            ResolvePendingLaunch("background process cleanup");
            SetStartStatus("正在清理 BFV / EA 后台进程...", RuntimeStatusSeverity.Info);
            var result = await Task.Run(() => BackgroundProcessCleanup.Clean(_context.Lifetime)).ConfigureAwait(true);
            _context.Log.Info($"Background cleanup: targets={result.Processes.Count}, stopped service={result.Service.Found}/{result.Service.Stopped}, failed={result.FailedProcessCount}.");
            if (!result.HadTargets)
                SetStartStatus("没有检测到需要清理的 BFV / EA 后台进程。", RuntimeStatusSeverity.Info);
            else if (result.Succeeded)
                SetStartStatus("已清理 BFV / EA 后台进程，请重新启动游戏。", RuntimeStatusSeverity.Success);
            else if (result.FailedProcessCount > 0 && result.Processes.Count > 0)
                SetStartStatus("清理未完成；请手动退出 EA 或重启电脑后重试。", RuntimeStatusSeverity.Warning);
            else
                SetStartStatus("清理后台进程失败，请重试。", RuntimeStatusSeverity.Warning);
            ClearStartupCleanupSuggestion();
            return result.Succeeded;
        }
        catch (Exception ex)
        {
            _context.Log.Error("Background cleanup failed: " + ex.Message);
            SetStartStatus("清理后台进程失败，请重试。", RuntimeStatusSeverity.Error);
            return false;
        }
        finally
        {
            _runtimeBusy = false;
            UpdateStatusLabels();
            _runtimeGate.Release();
        }
    }

    private async Task DisconnectForCleanupAsync()
    {
        MarkRuntimeSessionEndedSilently();
        var rcon = _rcon;
        _rcon = null;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        if (rcon is not null)
        {
            try { await rcon.DisposeAsync().ConfigureAwait(true); } catch { }
        }
        _controlPort = 0;
        _context.ClearSessions();
        SetFeatureUi(false);
    }

    private void SetTrackedGame(Process? process)
    {
        if (ReferenceEquals(_game, process))
            return;
        var previous = _game;
        _game = process;
        if (process is null)
        {
            _trackedExitWatcher.Clear();
            try { previous?.Dispose(); } catch { }
        }
        else
        {
            _trackedExitWatcher.Watch(process);
        }
        UpdateStatusLabels();
    }

    private void BeginRuntimeSession()
    {
        _runtimeSessionVersion++;
        _noticeState = RuntimeSessionNoticeState.Active;
    }

    private void MarkRuntimeSessionEndedSilently()
    {
        _runtimeSessionVersion++;
        _noticeState = RuntimeSessionNoticeState.None;
    }

    private void SetFeatureUi(bool granted)
    {
        if (_featureUiShown == granted)
        {
            if (granted)
                RaiseStatus();
            return;
        }
        _featureUiShown = granted;
        if (!granted)
        {
            _context.RoomSession.Clear();
            _context.ModLaunch.Clear();
            _context.ResetMapRotationToDefault();
            _context.JoinedRoom.Clear();
            _context.LanJoinedRoom.Clear();
            _context.RoomRoster.Clear();
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            ClearStartupCleanupSuggestion();
        }
        _context.Dispatcher.Post(() => AccessChanged?.Invoke(this, new RuntimeAccessChangedEventArgs(granted)));
    }

    private async Task<bool> HandleRconDisconnectedAsync(RconClient rcon, string reason)
    {
        if (!ReferenceEquals(_rcon, rcon))
            return false;
        var version = _runtimeSessionVersion;
        _rcon = null;
        _controlPort = 0;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        _context.RoomRoster.Clear();
        _context.ClearSessions();
        RestoreEaac("Control connection disconnected", showError: false);
        SetFeatureUi(false);
        _context.Log.Warn("RCON connection lost: " + reason);
        UpdateStatusLabels();

        if (_noticeState == RuntimeSessionNoticeState.None || version != _runtimeSessionVersion)
            return false;
        _noticeState = RuntimeSessionNoticeState.ControlLossPending;
        var processExited = _game is null || !IsTrackedGameRunning;
        if (!processExited)
            await Task.Delay(ControlLossGrace).ConfigureAwait(true);
        if (version != _runtimeSessionVersion)
            return false;
        if (IsTrackedGameRunning)
        {
            Notice(RuntimeLossKind.ControlDisconnected);
        }
        else if (_game is not null)
        {
            HandleSilentGameExit();
            Notice(RuntimeLossKind.GameExited);
        }
        else
        {
            Notice(RuntimeLossKind.ControlDisconnected);
        }
        return true;
    }

    private void OnTrackedGameExited(int pid)
    {
        if (_game is null || _game.Id != pid)
            return;
        if (_noticeState == RuntimeSessionNoticeState.ControlLossPending)
        {
            // The disconnect handler is already classifying this exit.
            return;
        }
        var hadActiveSession = _noticeState == RuntimeSessionNoticeState.Active && IsRconAuthenticated;
        HandleSilentGameExit();
        if (hadActiveSession)
            Notice(RuntimeLossKind.GameExited);
    }

    private void HandleSilentGameExit()
    {
        var rcon = _rcon;
        _rcon = null;
        _controlPort = 0;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        _context.RoomRoster.Clear();
        _context.ClearSessions();
        RestoreEaac("Tracked BFV exited", showError: false);
        SetTrackedGame(null);
        MarkRuntimeSessionEndedSilently();
        SetFeatureUi(false);
        if (rcon is not null)
        {
            try { _ = rcon.DisposeAsync().AsTask(); } catch { }
        }
        _context.Log.Info("Tracked Battlefield V exited; runtime session ended.");
        UpdateStatusLabels();
    }

    private void Notice(RuntimeLossKind kind)
    {
        _noticeState = RuntimeSessionNoticeState.Notified;
        var version = _runtimeSessionVersion;
        _context.Dispatcher.Post(() =>
        {
            if (version == _runtimeSessionVersion || _noticeState == RuntimeSessionNoticeState.Notified)
                AccessChanged?.Invoke(this, new RuntimeAccessChangedEventArgs(false, kind));
        });
    }

    private void UpdateStatusLabels()
    {
        if (_game is not null)
        {
            try
            {
                _game.Refresh();
                if (_game.HasExited)
                    _trackedExitWatcher.PollForExit();
            }
            catch
            {
                _trackedExitWatcher.PollForExit();
            }
        }
        if (_game is not null)
        {
            _observedGameRunning = true;
            SetGameStatus("游戏: 运行中 PID {0}", RuntimeStatusSeverity.Success, _game.Id);
        }
        else
        {
            var running = BfvLocator.FindRunning();
            _observedGameRunning = running is not null;
            if (running is null)
                SetGameStatus("游戏: 未运行", RuntimeStatusSeverity.Neutral);
            else
                SetGameStatus(running.TongaModuleState switch
                {
                    TongaModuleState.Loaded => "游戏: 运行中 PID {0} Tonga.dll",
                    TongaModuleState.Unknown => "游戏: 运行中 PID {0} 模块不可读",
                    _ => "游戏: 运行中 PID {0}"
                }, RuntimeStatusSeverity.Success, running.Pid);
        }
        if (_rcon is null)
            SetRconStatus("控制: 未连接", RuntimeStatusSeverity.Neutral);
        else if (_rcon.IsAuthenticated)
            SetRconStatus("控制: 已连接 {0}:{1}", RuntimeStatusSeverity.Success, _rcon.Host, _rcon.Port);
        else
            SetRconStatus("控制: 连接已断开", RuntimeStatusSeverity.Error);
        UpdateStartPageState();
        RaiseStatus();
    }

    private void UpdateStartPageState()
    {
        if (_rcon?.IsAuthenticated == true)
        {
            SetStartStatus("已连接 TONGA 运行时。", RuntimeStatusSeverity.Success);
            return;
        }
        if (_waitingForLaunch || _runtimeBusy)
            return;
        var running = _game is not null ? null : BfvLocator.FindRunning();
        if (_pendingLaunch.HasPending && !(running is not null && running.TongaModuleState == TongaModuleState.Loaded))
        {
            var configured = BfvLaunchOptions.Normalize(_context.Settings.LaunchMethod);
            if (_pendingLaunch.Method == configured &&
                _pendingLaunch.TryBeginReuse(DateTime.UtcNow, PendingLaunchReuseWindow, out _))
                SetStartStatus("已停止等待；Steam/EA 启动请求仍在进行，点击“继续等待”会继续等待，不会重复发起启动。", RuntimeStatusSeverity.Warning);
            else if (_pendingLaunch.TryBeginReuse(DateTime.UtcNow, PendingLaunchReuseWindow, out _))
                SetStartStatus("上一个启动请求仍在等待中，且使用的启动方式与当前不同；请切回原启动方式继续等待，或等待请求过期后再启动。", RuntimeStatusSeverity.Warning);
            else
                SetStartStatus("准备就绪。点击“启动游戏”。", RuntimeStatusSeverity.Neutral);
            return;
        }
        if (running is null)
        {
            SetStartStatus("准备就绪。点击“启动游戏”。", RuntimeStatusSeverity.Neutral);
            return;
        }
        if (running.TongaModuleState == TongaModuleState.Loaded)
        {
            var listeners = TcpListenerTable.GetListeningPorts(running.Pid);
            var hasListener = listeners.Count > 0 || _controlPort > 0;
            SetStartStatus(hasListener
                    ? "BFV 已运行并加载 Tonga.dll；点击“启动游戏”将尝试连接。若 TONGA 已停止接受新连接，需要完全退出 BFV 后重新启动。"
                    : "BFV 正在运行并加载了 Tonga.dll，但 TONGA 控制连接已关闭；请完全退出 BFV 后重新启动。",
                hasListener ? RuntimeStatusSeverity.Info : RuntimeStatusSeverity.Warning);
            return;
        }
        if (BfvLocator.IsEaacActive())
        {
            SetStartStatus("BFV 未加载 Tonga.dll 且 EAAC 正在运行，请先退出 BFV。", RuntimeStatusSeverity.Warning);
            return;
        }
        SetStartStatus(running.TongaModuleState == TongaModuleState.Unknown
                ? "无法读取 BFV 模块列表，请先退出 BFV。"
                : "BFV 已运行，点击“启动游戏”尝试注入。",
            RuntimeStatusSeverity.Warning);
    }

    public void RestoreEaac(string reason, bool showError)
    {
        var path = BfvLocator.NormalizeGamePath(_context.Settings.BfvPath);
        if (path is null)
            return;
        try
        {
            var result = EaacBypass.Restore(path);
            if (!result.RestoreSucceeded && showError)
                _context.Log.Warn($"Could not restore EAAC ({reason}): {result.Message}");
            else
                _context.Log.Info($"EAAC restore ({reason}): {result.Outcome}.");
        }
        catch (Exception ex)
        {
            _context.Log.Warn($"EAAC restore failed ({reason}): {ex.Message}");
        }
    }

    private static string DescribeLaunchProgress(LaunchProgressStage stage) => stage.ToString();

    private async Task MonitorLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _trackedExitWatcher.PollForExit();
                _context.Dispatcher.Post(() =>
                {
                    if (_disposed || _closing)
                        return;
                    UpdateStatusLabels();
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _closing = true;
        try { _monitorCts.Cancel(); } catch { }
        if (_monitorTask is not null)
        {
            try { await Task.WhenAny(_monitorTask, Task.Delay(1200)).ConfigureAwait(false); } catch { }
        }
        try { _launchWaitCts?.Cancel(); } catch { }
        MarkRuntimeSessionEndedSilently();
        var rcon = _rcon;
        _rcon = null;
        if (rcon is not null)
        {
            try
            {
                var dispose = rcon.DisposeAsync().AsTask();
                await Task.WhenAny(dispose, Task.Delay(1500)).ConfigureAwait(false);
            }
            catch { }
        }
        RestoreEaac("Launcher exit", showError: false);
        _trackedExitWatcher.Dispose();
        _monitorCts.Dispose();
        try { _game?.Dispose(); } catch { }
        _game = null;
        _runtimeGate.Dispose();
        _hostSettingsOperation.Dispose();
    }

    private enum RuntimeSessionNoticeState
    {
        None,
        Active,
        ControlLossPending,
        Notified
    }
}
