using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private enum LaunchProgressStage
    {
        None,
        WaitingForSteam,
        WaitingForGameInitialization,
        WaitingForControl
    }

    private const string InjectionReadyModuleName = BfvLocator.InjectionReadyModuleName;
    private const int RoutineRconPushLogIntervalSeconds = 60;
    private const int LaunchHeartbeatIntervalSeconds = 10;
    private const int LaunchSlowWarningSeconds = 90;
    private const int StableBfvObservationMilliseconds = 1000;
    private static readonly TimeSpan PendingLaunchReuseWindow = TimeSpan.FromMinutes(3);
    private static readonly HashSet<string> RoutineRconPushCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "clientstate",
        "modlist",
        "playerstats",
        "switchteam"
    };
    private readonly object _rconLogGate = new();
    private readonly Dictionary<string, (DateTimeOffset At, int Suppressed)> _rconRoutineLogs =
        new(StringComparer.Ordinal);
    private readonly PendingLaunchRequest _pendingLaunch = new();
    private CancellationTokenSource? _launchWaitCts;
    private DateTime _launchProgressStartedAtUtc;
    private DateTime _nextLaunchHeartbeatUtc;
    private DateTime _launchProgressHoldUntilUtc;
    private LaunchProgressStage _launchProgressStage;
    private int _lastLaunchProgressSecond = -1;
    private bool _launchSlowWarningLogged;

    private void SetLaunchWaiting(bool waiting)
    {
        if (_cancelWaitButton is null || _cancelWaitButton.IsDisposed)
            return;
        if (InvokeRequired)
        {
            PostToUi(() => SetLaunchWaiting(waiting));
            return;
        }

        _cancelWaitButton.Visible = waiting;
        _cancelWaitButton.Enabled = waiting;
    }

    private void CancelLaunchWait()
    {
        var cts = _launchWaitCts;
        if (cts is null || cts.IsCancellationRequested)
            return;

        _log.Info("Cancel requested while waiting for BFV and Tonga.dll injection; " +
                  "a still-pending Steam/EA launch request remains reusable on the next start attempt.");
        _startupCleanupSuggested = true;
        UpdateStartupCleanupRowVisibility();
        if (_cancelWaitButton is not null && !_cancelWaitButton.IsDisposed)
            _cancelWaitButton.Enabled = false;
        SetStartPageStatus("正在取消等待并恢复 EAAC...");
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The wait already finished.
        }
    }

    private void BeginLaunchProgress(LaunchProgressStage stage, DateTime startedAtUtc)
    {
        _launchProgressStartedAtUtc = startedAtUtc;
        _launchProgressStage = LaunchProgressStage.None;
        _lastLaunchProgressSecond = -1;
        _launchProgressHoldUntilUtc = DateTime.MinValue;
        _launchSlowWarningLogged = false;
        _nextLaunchHeartbeatUtc = DateTime.UtcNow.AddSeconds(LaunchHeartbeatIntervalSeconds);
        SetLaunchProgressStage(stage);
    }

    private void EndLaunchProgress()
    {
        _launchProgressStage = LaunchProgressStage.None;
        _lastLaunchProgressSecond = -1;
        _launchProgressHoldUntilUtc = DateTime.MinValue;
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
            _launchProgressHoldUntilUtc = DateTime.MinValue;
            _log.Info("Launch stage: " + DescribeLaunchStage(stage) + ".");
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
            _log.Info($"Launch progress: {DescribeLaunchStage(_launchProgressStage)}; elapsed {elapsedSeconds}s.");
        }

        if (!force && elapsedSeconds == _lastLaunchProgressSecond)
            return;

        _lastLaunchProgressSecond = elapsedSeconds;
        if (!force && now < _launchProgressHoldUntilUtc)
            return;

        var slow = elapsedSeconds >= LaunchSlowWarningSeconds;
        if (slow && !_launchSlowWarningLogged)
        {
            _launchSlowWarningLogged = true;
            _log.Warn($"Launch is still in stage '{DescribeLaunchStage(_launchProgressStage)}' after {elapsedSeconds}s; " +
                      "check the Steam/EA launch chain and sign-in state if it persists.");
            _startupCleanupSuggested = true;
            UpdateStartupCleanupRowVisibility();
        }

        SetStartPageStatus(
            GetLaunchProgressSource(_launchProgressStage, slow),
            slow ? StartWarningColor : UiTheme.TextPrimary);
    }

    private static string GetLaunchProgressSource(LaunchProgressStage stage, bool slow)
    {
        var suffix = slow
            ? "；长时间无进展时请检查 Steam/EA 启动链和登录状态"
            : string.Empty;
        return stage switch
        {
            LaunchProgressStage.WaitingForSteam =>
                "等待 Steam/EA 拉起 BFV" + suffix,
            LaunchProgressStage.WaitingForGameInitialization =>
                "等待 BFV 初始化" + suffix,
            LaunchProgressStage.WaitingForControl =>
                "等待控制端口/RCON 认证" + suffix,
            _ => "等待 Steam/EA 拉起 BFV" + suffix
        };
    }

    private static string DescribeLaunchStage(LaunchProgressStage stage) => stage switch
    {
        LaunchProgressStage.WaitingForSteam => "waiting for Steam/EA to start BFV",
        LaunchProgressStage.WaitingForGameInitialization => "waiting for BFV initialization",
        LaunchProgressStage.WaitingForControl => "waiting for control port/RCON authentication",
        _ => "idle"
    };

    private void ResolvePendingLaunch(string reason)
    {
        if (!_pendingLaunch.HasPending)
            return;

        _pendingLaunch.Clear();
        _log.Info("Pending Steam/EA launch request resolved: " + reason + ".");
    }

    private async Task<bool> EnsureRuntimeAsync()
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
            await _runtimeGate.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        var previousButtonState = _startGameButton.Enabled;
        try
        {
            if (_closing)
                return false;
            if (_rcon?.IsAuthenticated == true)
            {
                SetFeatureUi(true);
                return true;
            }

            _startGameButton.Enabled = false;
            SetStartPageStatus("正在检查 BFV、Tonga.dll 与 EAAC 状态...");
            _log.Info("Starting/attaching the TONGA runtime...");
            if (!string.IsNullOrWhiteSpace(_controlHostBox.Text) && _controlHostBox.Text.Trim() != "127.0.0.1")
                _log.Warn("Control host is not 127.0.0.1; only use a host you trust.");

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
                    _gamePath = running.Path;
                    _bfvPathBox.Text = running.Path;
                    _settings.BfvPath = running.Path;
                }

                PrepareBotBehaviorSessions();
                _log.Info($"BFV is already running (PID {running.Pid}, Tonga.dll=" +
                          $"{DescribeTongaState(running.TongaModuleState)}, EAAC={eaacActive}).");
                ResolvePendingLaunch("BFV is already running");
            }

            if (process is null)
            {
                if (!ResolveGamePathForLaunch())
                    return false;
                if (!EnsureRuntimeDllPath())
                    return false;
                PrepareBotBehaviorSessions();

                var installKind = BfvLocator.DetectInstallKind(_gamePath);
                var configuredMethod = BfvLaunchOptions.Normalize(_settings.LaunchMethod);
                var launchMethod = BfvLaunchOptions.ResolveForSettings(
                    configuredMethod,
                    installKind,
                    _settings.CustomLaunchUri);
                if (launchMethod != configuredMethod)
                {
                    if (configuredMethod == BfvLaunchMethod.Steam && installKind == BfvInstallKind.Ea)
                        _log.Info("Detected an EA-installed BFV; using the EA launch method for the Steam default.");
                    else
                        _log.Info($"Configured launch method is unavailable; using {GetLaunchMethodDisplayName(launchMethod)}.");
                }

                var now = DateTime.UtcNow;
                var pendingWithinWindow = _pendingLaunch.TryBeginReuse(
                    now, PendingLaunchReuseWindow, out var pendingAge);
                if (pendingWithinWindow &&
                    _pendingLaunch.Method is { } pendingMethod &&
                    pendingMethod != launchMethod)
                {
                    _log.Warn($"Refusing to launch through {GetLaunchMethodDisplayName(launchMethod)} while a pending " +
                              $"{GetLaunchMethodDisplayName(pendingMethod)} request is still inside the reuse window.");
                    UiMessageBox.Show(this,
                        Loc.F("上一次启动请求使用的是 {0}，请切回该启动方式并继续等待，或等待请求过期后再启动。",
                            GetLaunchMethodDisplayName(pendingMethod)),
                        Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                var reusePending = pendingWithinWindow &&
                                   _pendingLaunch.Method == launchMethod;
                if (reusePending)
                {
                    _log.Info($"Reusing the pending {GetLaunchMethodDisplayName(launchMethod)} launch request from " +
                              $"{pendingAge.TotalSeconds:0}s ago; not issuing another protocol launch request.");
                }
                else if (_pendingLaunch.HasPending)
                {
                    _log.Info("The pending Steam/EA launch request exceeded the reuse window or its method changed; issuing a new request.");
                    _pendingLaunch.Clear();
                }

                if (!EnsureRconPasswordForLaunch())
                    return false;

                var disable = EaacBypass.Disable(_gamePath!);
                _log.Info(disable.Message);
                if (!disable.UsableForLaunch)
                {
                    ShowEaacDisableFailure(disable);
                    return false;
                }

                try
                {
                    if (!reusePending)
                    {
                        // Steam/EA create the real game process through their
                        // official protocol handlers; BFV's hidden intermediate
                        // launcher is no longer invoked directly.
                        var method = launchMethod;
                        await Task.Run(() => BfvProcessLauncher.Start(method, _settings.CustomLaunchUri));
                        _pendingLaunch.RecordRequested(DateTime.UtcNow, method);
                        _log.Info($"Requested BFV launch through {GetLaunchMethodDisplayName(method)} " +
                                  $"({GetLaunchUri(method)}).");
                    }

                    waitForLaunchedGame = true;
                    process = null;
                    _game = null;
                    BeginLaunchProgress(
                        LaunchProgressStage.WaitingForSteam,
                        _pendingLaunch.RequestedAtUtc ?? DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    _log.Error($"Could not start BFV through {GetLaunchMethodDisplayName(launchMethod)}: {ex.Message}");
                    SuggestStartupCleanup();
                    RestoreEaac("Game launch request failed", showError: false);
                    var failureMessage = launchMethod switch
                    {
                        BfvLaunchMethod.Steam => Loc.T("无法通过 Steam 启动游戏。\n\n请确认 Steam 已安装并已登录，然后重试。"),
                        BfvLaunchMethod.Ea => Loc.T("无法通过 EA 启动游戏。\n\n请确认 EA App 已安装并已登录，然后重试。"),
                        _ => Loc.F("无法通过 {0} 启动游戏。\n\n请确认自定义 URI 和对应的协议处理程序后重试。",
                            GetLaunchMethodDisplayName(launchMethod))
                    };
                    UiMessageBox.Show(this,
                        failureMessage,
                        Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
            }
            else
            {
                _game = process;
            }

            if (waitForLaunchedGame)
            {
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                _launchWaitCts = waitCts;
                SetLaunchWaiting(true);
                try
                {
                    var launchInjection = await WaitForLaunchedGameInjectionAsync(waitCts.Token);
                    process = launchInjection.Process;
                    _game = process;

                    if (launchInjection.Canceled || _closing)
                    {
                        if (!_closing)
                        {
                            _log.Info("Stopped waiting for BFV/Tonga.dll at the user's request.");
                            RestoreEaac("Launch wait canceled", showError: true);
                        }

                        return false;
                    }

                    if (process is null)
                        return false;

                    if (launchInjection.AlreadyLoaded)
                    {
                        _log.Info("Tonga.dll is already loaded in BFV.");
                        RestoreEaac("Tonga.dll was already loaded", showError: true);
                    }
                    else
                    {
                        _log.Info("Tonga.dll injected into BFV.");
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
                    _log.Info("Tonga.dll is already loaded in BFV; checking existing TONGA control listener.");
                    existingPort = FindExistingControlPort(process.Id);
                    if (existingPort is null)
                    {
                        RestoreEaac("Tonga.dll loaded but TONGA control listener is unavailable", showError: true);
                        _log.Warn("Tonga.dll is loaded in BFV, but no TONGA control listener is running. " +
                                  "The runtime must be restarted after its last control connection closes.");
                        ShowControlConnectionClosedMessage();
                        return false;
                    }

                    _log.Info($"Existing TONGA control listener found on port {existingPort.Value}; skipping injection.");
                    if (!EnsureRconPasswordForExistingRuntime())
                        return false;
                    RestoreEaac("Tonga.dll was already loaded", showError: true);
                }
                else if (moduleState == TongaModuleState.Unknown)
                {
                    _log.Warn("BFV's module list is not readable (Tonga.dll state is Unknown).");
                    existingPort = FindExistingControlPort(process.Id);
                    if (existingPort is null)
                    {
                        ShowRunningGameNotReadyMessage(moduleState, BfvLocator.IsEaacActive());
                        return false;
                    }

                    _log.Info($"Existing TONGA control listener found on port {existingPort.Value}; skipping injection.");
                    if (!EnsureRconPasswordForExistingRuntime())
                        return false;
                    RestoreEaac("Existing TONGA control listener found", showError: true);
                }
                else
                {
                    if (BfvLocator.IsEaacActive())
                    {
                        ShowRunningGameNotReadyMessage(moduleState, true);
                        return false;
                    }

                    if (!EnsureRconPasswordForLaunch())
                        return false;
                    if (!EnsureRuntimeDllPath())
                        return false;

                    var injection = DllInjector.EnsureInjected(process, _runtimeDllPath!);
                    if (!injection.Succeeded)
                    {
                        _log.Error($"Injection failed: {injection.Outcome}: {injection.Message}");
                        SuggestStartupCleanup();
                        UiMessageBox.Show(this,
                            Loc.T("无法连接游戏。\n\n请完全退出 BFV 和 EAAC，或以管理员身份运行启动器后重试。"),
                            Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return false;
                    }

                    _log.Info("Tonga.dll injected into BFV.");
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
                _log.Error("BFV exited before the TONGA runtime could be attached.");
                SuggestStartupCleanup();
                UiMessageBox.Show(this, Loc.T("游戏已退出。\n\n请重新启动游戏。"),
                    Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            var port = existingPort ?? await WaitForControlPortAsync(process.Id, _lifetime.Token);
            if (port is null)
            {
                _log.Error("The TONGA remote-control port was not discovered within 30 seconds.");
                SuggestStartupCleanup();
                UiMessageBox.Show(this,
                    Loc.T("未找到游戏控制端口。\n\n请重启 BFV 后重试。"),
                    Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            _controlPort = port.Value;
            if (!await ConnectRconAsync(process.Id, port.Value))
            {
                SuggestStartupCleanup();
                return false;
            }

            SetFeatureUi(true);
            _log.Info("TONGA runtime is ready; feature pages unlocked.");
            return true;
        }
        catch (OperationCanceledException) when (_closing)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (_closing || IsDisposed)
            {
                _log.Info("Runtime attempt ended during shutdown: " + ex.Message);
                return false;
            }

            _log.Error("Runtime connection failed: " + ex.Message);
            SuggestStartupCleanup();
            UiMessageBox.Show(this, Loc.T("连接游戏失败。\n\n请确认 BFV 正在运行后重试。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            EndLaunchProgress();
            if (!_closing && !IsDisposed)
            {
                if (!_backgroundCleanupRunning)
                    _startGameButton.Enabled = previousButtonState;
                UpdateStatusLabels();
            }
            _runtimeGate.Release();
        }
    }

    /// <summary>
    /// Mirrors TONGA's injector: every poll scans all bfv.exe processes and
    /// waits until one has Tonga.dll or Extension.Twinkle.Codec.dll. A slow
    /// Steam/EA launch chain can leave no bfv.exe for minutes, so there is no
    /// fixed timeout - only Cancel or closing the launcher ends the wait.
    /// </summary>
    private async Task<(Process? Process, bool AlreadyLoaded, bool Canceled)> WaitForLaunchedGameInjectionAsync(CancellationToken cancellationToken)
    {
        var nextInjectionAttempt = DateTime.MinValue;
        var nextFailureLog = DateTime.MinValue;
        var lastWaitingKey = string.Empty;
        var loggedUnknownPids = new HashSet<int>();
        var loggedReadyPid = -1;
        var candidateFirstSeenUtc = new Dictionary<int, DateTime>();

        while (true)
        {
            if (_closing)
                return (null, false, true);
            if (cancellationToken.IsCancellationRequested)
                return (null, false, true);

            var now = DateTime.UtcNow;
            var runningGames = BfvLocator.FindAllRunning();
            Process? readyGame = null;
            var waitingKeyParts = new List<string>();
            var observedCandidates = new HashSet<int>();
            var stableBfvSeen = false;

            foreach (var running in runningGames)
            {
                if (running.TongaModuleState == TongaModuleState.Loaded)
                {
                    try
                    {
                        var loadedGame = Process.GetProcessById(running.Pid);
                        _log.Info($"Tonga.dll is already loaded in BFV (PID {running.Pid}).");
                        ResolvePendingLaunch("Tonga.dll is already loaded");
                        return (loadedGame, true, false);
                    }
                    catch
                    {
                        // The process disappeared; keep scanning.
                        continue;
                    }
                }

                if (running.InjectionReady)
                {
                    try
                    {
                        readyGame = Process.GetProcessById(running.Pid);
                    }
                    catch
                    {
                        // The process disappeared; keep scanning.
                    }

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

                if (running.TongaModuleState == TongaModuleState.Unknown)
                {
                    if (loggedUnknownPids.Add(running.Pid))
                    {
                        _log.Warn($"BFV module list is unreadable for PID {running.Pid}; Tonga.dll and {InjectionReadyModuleName} are unknown.");
                    }

                    waitingKeyParts.Add(running.Pid + ":unknown");
                    continue;
                }

                waitingKeyParts.Add(running.Pid + ":" + running.TongaModuleState);
            }

            if (readyGame is null)
            {
                foreach (var pid in candidateFirstSeenUtc.Keys
                             .Where(pid => !observedCandidates.Contains(pid))
                             .ToList())
                {
                    candidateFirstSeenUtc.Remove(pid);
                }
            }

            if (readyGame is not null)
            {
                SetLaunchProgressStage(LaunchProgressStage.WaitingForGameInitialization);
                ResolvePendingLaunch("BFV process with " + InjectionReadyModuleName + " is present");
                if (loggedReadyPid != readyGame.Id)
                {
                    loggedReadyPid = readyGame.Id;
                    _log.Info($"{InjectionReadyModuleName} is loaded (PID {readyGame.Id}); attempting Tonga.dll injection.");
                }

                if (DateTime.UtcNow >= nextInjectionAttempt)
                {
                    try
                    {
                        var injection = DllInjector.EnsureInjected(readyGame, _runtimeDllPath!);
                        if (injection.Succeeded)
                        {
                            _log.Info($"Tonga.dll injected into BFV (PID {readyGame.Id}).");
                            return (readyGame, false, false);
                        }

                        if (DateTime.UtcNow >= nextFailureLog)
                        {
                            _log.Warn($"Tonga.dll injection attempt failed (PID {readyGame.Id}, {injection.Outcome}): {injection.Message}");
                            nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                            _launchProgressHoldUntilUtc = nextFailureLog;
                            SetStartPageStatus("Tonga.dll 注入暂未成功，正在重试...", StartWarningColor);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (DateTime.UtcNow >= nextFailureLog)
                        {
                            _log.Warn($"Tonga.dll injection attempt failed (PID {readyGame.Id}): {ex.Message}");
                            nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                            _launchProgressHoldUntilUtc = nextFailureLog;
                            SetStartPageStatus("Tonga.dll 注入暂未成功，正在重试...", StartWarningColor);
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
                if (stableBfvSeen)
                {
                    SetLaunchProgressStage(LaunchProgressStage.WaitingForGameInitialization);
                    ResolvePendingLaunch("BFV process is initializing");
                }
                else
                {
                    SetLaunchProgressStage(LaunchProgressStage.WaitingForSteam);
                }

                var waitingKey = waitingKeyParts.Count == 0 ? "none" : string.Join(";", waitingKeyParts);
                if (!string.Equals(waitingKey, lastWaitingKey, StringComparison.Ordinal))
                {
                    lastWaitingKey = waitingKey;
                    if (waitingKey == "none")
                    {
                        _log.Info("Waiting for a BFV process to appear after the TONGA-style launch...");
                    }
                    else
                    {
                        _log.Info($"Detected BFV process(es) [{waitingKey}] while waiting for {InjectionReadyModuleName}...");
                    }
                }

                UpdateLaunchProgress();
            }

            try
            {
                await Task.Delay(200, cancellationToken);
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

    private void ShowRunningGameNotReadyMessage(TongaModuleState state, bool eaacActive)
    {
        _log.Error($"Running BFV is not ready for TONGA: Tonga.dll state={DescribeTongaState(state)}, EAAC={eaacActive}.");
        _startupCleanupSuggested = true;
        UpdateStartupCleanupRowVisibility();

        UiMessageBox.Show(this,
            Loc.T("BFV 正在运行，但还没有准备好。\n\n请完全退出 BFV 后，再回到启动页点击“启动游戏”。"),
            Loc.T("需要先退出 BFV"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ShowControlConnectionClosedMessage()
    {
        _startupCleanupSuggested = true;
        UpdateStartupCleanupRowVisibility();
        UiMessageBox.Show(this,
            Loc.T("BFV 正在运行并加载了 Tonga.dll，但 TONGA 本地控制连接已关闭。\n\n" +
                  "关闭启动器或断开控制连接会使最后一个控制连接断开；TONGA 随后停止本地控制监听。" +
                  "请完全退出 BFV 后重新启动游戏。"),
            Loc.T("需要重启 BFV"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ShowEaacDisableFailure(EaacBypassResult result)
    {
        _log.Error("Could not disable EAAC: " + result.Message);
        UiMessageBox.Show(this,
            Loc.T("无法准备游戏环境。\n\n请完全退出 BFV 和 EAAC，或以管理员身份运行启动器后重试。"),
            Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private int? FindExistingControlPort(int pid)
    {
        var listeners = TcpListenerTable.GetListeningPorts(pid);
        var forced = (int)_controlPortNumeric.Value;
        if (forced > 0 && listeners.Contains(forced))
            return forced;

        var logPort = TongaLogReader.ReadRemoteControlPort(TongaLogReader.FindLatestLog(_paths));
        if (logPort is not null && listeners.Contains(logPort.Value))
            return logPort;

        var configPort = _config.TryGetLanEndpointPort();
        if (configPort is not null && listeners.Contains(configPort.Value))
            return configPort;

        if (listeners.Count == 1)
            return listeners[0];

        return null;
    }

    private bool ResolveGamePathForLaunch()
    {
        var path = BfvLocator.NormalizeGamePath(_bfvPathBox.Text) ?? BfvLocator.FindInstalled();
        if (path is null)
        {
            using var dialog = new OpenFileDialog
            {
                Title = Loc.T("选择 bfv.exe"),
                // Default location; the user can still navigate elsewhere.
                Filter = Loc.T("bfv.exe|bfv.exe|可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*"),
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                path = BfvLocator.NormalizeGamePath(dialog.FileName);
                if (path is null)
                {
                    UiMessageBox.Show(this, Loc.T("选择的文件不是 bfv.exe，请重新选择。"),
                        Loc.T("BFV 路径"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        if (path is null)
        {
            UiMessageBox.Show(this,
                Loc.T("未找到 bfv.exe。\n\n请选择游戏安装目录中的 bfv.exe。"),
                Loc.T("BFV 路径"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        _gamePath = path;
        _bfvPathBox.Text = path;
        _settings.BfvPath = path;
        return true;
    }

    private bool EnsureRuntimeDllPath()
    {
        var selectedByDialog = false;
        var enteredPath = _dllPathBox.Text.Trim();
        var explicitlySelected = _settings.TongaDllPathExplicit ||
            (!string.IsNullOrEmpty(enteredPath) && !IsSamePath(enteredPath, _runtimeDllPath));
        var path = _paths.FindConfiguredRuntimeDll(enteredPath, explicitlySelected);
        if (path is null)
        {
            UiMessageBox.Show(this,
                Loc.T("未找到 Tonga.dll。\n\n请在“设置与诊断”中选择文件。"),
                Loc.T("Tonga.dll 路径"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

            using var dialog = new OpenFileDialog
            {
                Title = Loc.T("选择 Tonga.dll"),
                Filter = Loc.T("Tonga.dll|Tonga.dll|DLL 文件 (*.dll)|*.dll|所有文件 (*.*)|*.*"),
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;
            path = _paths.FindRuntimeDll(dialog.FileName);
            if (path is null)
                return false;
            selectedByDialog = true;
        }

        _runtimeDllPath = path;
        _dllPathBox.Text = path;
        _settings.TongaDllPath = path;
        _settings.TongaDllPathExplicit = selectedByDialog ||
            (explicitlySelected && IsSamePath(path, enteredPath));
        UpdateDllHashLabel();
        return true;
    }

    private bool EnsureRconPasswordForLaunch()
    {
        if (!string.IsNullOrEmpty(_config.RconPassword))
            return true;

        var generated = _config.EnsureRconPassword();
        _rconPasswordBox.Text = generated;
        try
        {
            TongaConfigStore.Save(_config, _paths);
            _log.Info("Generated an RCON password and saved it to Tonga.cfg (value hidden).");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Could not save the generated RCON password: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("无法保存配置，请检查文件权限后重试。"),
                Loc.T("RCON 密码"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private bool EnsureRconPasswordForExistingRuntime()
    {
        if (!string.IsNullOrEmpty(_config.RconPassword))
            return true;

        var latestLog = TongaLogReader.FindLatestLog(_paths);
        if (TongaLogReader.TryReadGeneratedRconPassword(latestLog, out var generated))
        {
            _config.RconPassword = generated;
            _rconPasswordBox.Text = generated;
            try
            {
                TongaConfigStore.Save(_config, _paths);
                _log.Info("Recovered the runtime-generated RCON password from the TONGA log and saved it to Tonga.cfg (value hidden).");
            }
            catch (Exception ex)
            {
                _log.Warn("Could not save recovered RCON password: " + ex.Message);
            }

            return true;
        }

        UiMessageBox.Show(this,
            Loc.T("没有可用的 RCON 密码。\n\n请在“设置与诊断”中填写密码后重试。"),
            Loc.T("RCON 密码"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    private static bool HasProcessExited(Process process)
    {
        try { return process.HasExited; }
        catch { return true; }
    }

    private async Task<int?> WaitForControlPortAsync(int pid, CancellationToken cancellationToken)
    {
        var forced = (int)_controlPortNumeric.Value;
        if (forced > 0)
        {
            _log.Info($"Using configured control port {forced}.");
            return forced;
        }

        if (!string.IsNullOrWhiteSpace(_controlHostBox.Text) &&
            !_controlHostBox.Text.Trim().Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
            !_controlHostBox.Text.Trim().Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            _log.Warn("Control host is not loopback and no explicit control port is set.");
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
            var configPort = _config.TryGetLanEndpointPort();

            if (DateTime.UtcNow >= nextLogRefreshUtc)
            {
                nextLogRefreshUtc = DateTime.UtcNow.AddSeconds(2);
                var latest = TongaLogReader.FindLatestLog(_paths);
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
                    if (info.Exists &&
                        (info.LastWriteTimeUtc != latestLogWriteUtc || info.Length != latestLogLength))
                    {
                        latestLogWriteUtc = info.LastWriteTimeUtc;
                        latestLogLength = info.Length;
                        latestLogPort = TongaLogReader.ReadRemoteControlPort(latestLogPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The runtime may still be creating or rotating its log.
                }
            }

            var logPort = latestLogPort;
            if (logPort is not null && listeners.Contains(logPort.Value))
                return logPort;
            if (configPort is not null && listeners.Contains(configPort.Value))
                return configPort;
            if (listeners.Count == 1)
                return listeners[0];

            await Task.Delay(300, cancellationToken);
        }

        return null;
    }

    private async Task<bool> ConnectRconAsync(int pid, int port)
    {
        if (_rcon is not null)
        {
            var old = _rcon;
            _rcon = null;
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            try { await old.DisposeAsync(); } catch { }
        }

        var host = string.IsNullOrWhiteSpace(_controlHostBox.Text) ? "127.0.0.1" : _controlHostBox.Text.Trim();
        var authTimeoutSeconds = (int)_rconAuthTimeoutNumeric.Value;
        try
        {
            _roomRoster.Clear();
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            var rcon = await RconClient.ConnectAsync(
                host, port, _config.RconPassword, _lifetime.Token,
                authTimeout: TimeSpan.FromSeconds(authTimeoutSeconds),
                messageHandler: message =>
                {
                    if (_closing)
                        return;

                    if (RuntimeSettingsSnapshot.TryCreate(message, out var snapshot))
                        Volatile.Write(ref _runtimeSettings, snapshot);
                    if (RuntimeConsoleFeedback.TryCreate(message, out var feedback))
                        Volatile.Write(ref _runtimeConsoleFeedback, feedback);
                    _roomRoster.Apply(message);
                    LogRconReceivedMessage(message);
                });
            _rcon = rcon;
            rcon.Notice += notice =>
            {
                if (!_closing)
                    _log.Info("RCON: " + notice);
            };
            rcon.Disconnected += reason =>
            {
                if (_closing)
                    return;
                PostToUi(() =>
                {
                    if (!ReferenceEquals(_rcon, rcon))
                        return;
                    _rcon = null;
                    Volatile.Write(ref _runtimeSettings, null);
                    Volatile.Write(ref _runtimeConsoleFeedback, null);
                    _log.Warn("RCON connection closed: " + reason);
                    RestoreEaac("RCON disconnected", showError: false);
                    SetFeatureUi(false);
                    UpdateStatusLabels();
                    _ = rcon.DisposeAsync();
                });
            };

            _log.Info($"RCON authenticated on {host}:{port}.");
            UpdateStatusLabels();
            return true;
        }
        catch (RconAuthenticationException ex)
        {
            _log.Error("RCON authentication failed: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("连接被拒绝。\n\n请确认 RCON 密码与当前游戏一致，必要时重启游戏后重试。"),
                Loc.T("RCON 认证失败"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        catch (OperationCanceledException) when (_closing)
        {
            return false;
        }
        catch (Exception ex)
        {
            _log.Error("RCON connection failed: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("连接游戏失败。\n\n请确认 BFV 正在运行后重试。"),
                Loc.T("TONGA 控制连接"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    /// <summary>
    /// TONGA pushes routine state snapshots (clientstate/modlist/playerstats/
    /// switchteam) every couple of seconds. Writing every push to the launcher
    /// log floods the log file and wakes the log-backed console pages on the UI
    /// thread, so keep the first line, throttle repeats, and report how many
    /// were skipped when the summary is next written.
    /// </summary>
    private void LogRconReceivedMessage(RconMessage message)
    {
        var summary = message.Summary;
        var command = message.Command;
        if (string.IsNullOrEmpty(command) || !RoutineRconPushCommands.Contains(command))
        {
            _log.Info("RCON << " + summary);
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

        var suffix = suppressed > 0
            ? $" (+{suppressed} repeated push message(s) suppressed)"
            : string.Empty;
        _log.Info("RCON << " + summary + suffix);
    }
}
