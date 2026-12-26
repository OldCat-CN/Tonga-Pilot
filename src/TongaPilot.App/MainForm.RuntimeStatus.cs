using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private enum RuntimeLossNotice
    {
        GameExited,
        ControlDisconnected
    }

    private enum RuntimeSessionNoticeState
    {
        None,
        Active,
        ControlLossPending,
        Notified
    }

    private const int RuntimeStatusWatchdogIntervalMilliseconds = 1000;
    private const int ControlLossClassificationDelayMilliseconds = 1500;

    private readonly ProcessExitWatcher _trackedGameExitWatcher = new();
    private readonly ProcessExitWatcher _observedGameExitWatcher = new();
    private Process? _observedGame;
    private Process? _suppressedGameExitFor;
    private System.Windows.Forms.Timer? _runtimeStatusWatchdog;
    private RuntimeSessionNoticeState _runtimeSessionNoticeState;
    private int _runtimeSessionVersion;
    private long _pendingControlLossDeadlineTicks;

    private void InitializeRuntimeStatusMonitoring()
    {
        _trackedGameExitWatcher.Exited += OnTrackedGameExitEvent;
        _observedGameExitWatcher.Exited += OnObservedGameExitEvent;
    }

    private void StartRuntimeStatusWatchdog()
    {
        if (_runtimeStatusWatchdog is not null)
            return;

        var timer = new System.Windows.Forms.Timer
        {
            Interval = RuntimeStatusWatchdogIntervalMilliseconds
        };
        timer.Tick += OnRuntimeStatusWatchdogTick;
        _runtimeStatusWatchdog = timer;
        timer.Start();
    }

    private void StopRuntimeStatusMonitoring()
    {
        var timer = _runtimeStatusWatchdog;
        _runtimeStatusWatchdog = null;
        if (timer is not null)
        {
            timer.Stop();
            timer.Tick -= OnRuntimeStatusWatchdogTick;
            timer.Dispose();
        }

        _trackedGameExitWatcher.Dispose();
        _observedGameExitWatcher.Dispose();
        _trackedGameExitWatcher.Exited -= OnTrackedGameExitEvent;
        _observedGameExitWatcher.Exited -= OnObservedGameExitEvent;
        ClearObservedGame();
        _runtimeSessionNoticeState = RuntimeSessionNoticeState.None;
        _pendingControlLossDeadlineTicks = 0;
    }

    /// <summary>
    /// Sets the one process tracked as the current game session. The tracker is
    /// replaced only through this helper so the exit subscription follows the
    /// process object and stale callbacks cannot target a later game.
    /// </summary>
    private void SetTrackedGame(Process? process)
    {
        if (ReferenceEquals(_game, process))
            return;

        _trackedGameExitWatcher.Clear();
        _game = process;
        _suppressedGameExitFor = null;
        if (process is null)
            return;

        ClearObservedGame();
        try
        {
            _trackedGameExitWatcher.Watch(process);
        }
        catch (Exception ex)
        {
            _log.Warn($"Could not arm BFV exit notifications for PID {process.Id}: {ex.Message}");
        }

        // Covers a process that exits between the caller's observation and the
        // event subscription. The callback is queued, so clearing the tracked
        // process here cannot re-enter the caller.
        _trackedGameExitWatcher.PollForExit();
    }

    private void OnTrackedGameExitEvent(int pid)
    {
        QueueRuntimeStatusAction(() => HandleTrackedGameExited(pid));
    }

    private void OnObservedGameExitEvent(int pid)
    {
        QueueRuntimeStatusAction(() => HandleObservedGameExited(pid));
    }

    private void QueueRuntimeStatusAction(Action action)
    {
        if (_closing || IsDisposed)
            return;
        try
        {
            if (IsHandleCreated)
                BeginInvoke(action);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnRuntimeStatusWatchdogTick(object? sender, EventArgs e)
    {
        if (_closing || IsDisposed)
            return;

        // A process that exits just as the grace window expires must be
        // classified as an exit, not as a control-only disconnect.
        if (_trackedGameExitWatcher.PollForExit())
            return;
        _observedGameExitWatcher.PollForExit();

        if (_runtimeSessionNoticeState == RuntimeSessionNoticeState.ControlLossPending &&
            Environment.TickCount64 >= _pendingControlLossDeadlineTicks)
        {
            ShowRuntimeLossNotice(_runtimeSessionVersion, RuntimeLossNotice.ControlDisconnected);
        }
    }

    private void HandleTrackedGameExited(int pid)
    {
        if (_closing || IsDisposed)
            return;

        var game = _game;
        if (game is null || game.Id != pid || !HasProcessExited(game))
            return;

        var sessionVersion = _runtimeSessionVersion;
        var sessionState = _runtimeSessionNoticeState;
        var shutdownByLauncher = _exitGameShutdownInProgress || _exitConfirmationPassed;
        var backgroundCleanup = _backgroundCleanupRunning;
        var suppressGameExitNotice = ReferenceEquals(_suppressedGameExitFor, game);

        _log.Info($"Tracked BFV exited (PID {pid}).");
        SetTrackedGame(null);

        if (shutdownByLauncher || backgroundCleanup || suppressGameExitNotice)
            return;

        var rcon = _rcon;
        if (rcon is not null)
        {
            _rcon = null;
            Volatile.Write(ref _runtimeSettings, null);
            Volatile.Write(ref _runtimeConsoleFeedback, null);
            _log.Info("Dropped the local RCON connection after the tracked BFV exited.");
            _ = rcon.DisposeAsync();
        }

        RestoreEaac("Tracked BFV exited", showError: false);
        ReturnToStartAfterRuntimeLoss();

        if (sessionVersion == _runtimeSessionVersion &&
            sessionState != RuntimeSessionNoticeState.Notified)
        {
            ShowRuntimeLossNotice(sessionVersion, RuntimeLossNotice.GameExited);
        }
    }

    private void HandleRconDisconnected(RconClient rcon, string reason)
    {
        if (_closing || IsDisposed)
            return;
        if (!ReferenceEquals(_rcon, rcon))
            return;

        var sessionVersion = _runtimeSessionVersion;
        var sessionState = _runtimeSessionNoticeState;
        var gameAtLoss = _game;
        var gameAlreadyExited = gameAtLoss is not null && HasProcessExited(gameAtLoss);
        var suppressNotice = _exitGameShutdownInProgress || _exitConfirmationPassed ||
                             _backgroundCleanupRunning;

        _rcon = null;
        Volatile.Write(ref _runtimeSettings, null);
        Volatile.Write(ref _runtimeConsoleFeedback, null);
        _log.Warn("RCON connection closed: " + reason);

        if (gameAlreadyExited && ReferenceEquals(_game, gameAtLoss))
            SetTrackedGame(null);

        RestoreEaac("RCON disconnected", showError: false);
        ReturnToStartAfterRuntimeLoss();
        _ = rcon.DisposeAsync();

        if (suppressNotice ||
            sessionState != RuntimeSessionNoticeState.Active ||
            sessionVersion != _runtimeSessionVersion)
        {
            return;
        }

        // The page update above may already have queued an exit handler for a
        // game that exited during it; that handler owns the exit classification
        // and the short grace window below only applies while it is still alive.
        var gameExited = gameAlreadyExited ||
                         (gameAtLoss is not null && _game is null);
        if (gameExited)
        {
            ShowRuntimeLossNotice(sessionVersion, RuntimeLossNotice.GameExited);
        }
        else if (gameAtLoss is not null)
        {
            // The runtime usually closes its control socket a little before
            // bfv.exe terminates. Give the exit event a short window to
            // identify the single loss as a game exit instead of showing a
            // control-disconnect dialog followed by a second dialog.
            _runtimeSessionNoticeState = RuntimeSessionNoticeState.ControlLossPending;
            _pendingControlLossDeadlineTicks =
                Environment.TickCount64 + ControlLossClassificationDelayMilliseconds;
        }
        else
        {
            ShowRuntimeLossNotice(sessionVersion, RuntimeLossNotice.ControlDisconnected);
        }
    }

    private void ShowRuntimeLossNotice(int sessionVersion, RuntimeLossNotice notice)
    {
        if (sessionVersion != _runtimeSessionVersion)
            return;
        if (_runtimeSessionNoticeState == RuntimeSessionNoticeState.Notified)
            return;

        _runtimeSessionNoticeState = RuntimeSessionNoticeState.Notified;
        _pendingControlLossDeadlineTicks = 0;
        if (_closing || IsDisposed)
            return;

        var gameExited = notice == RuntimeLossNotice.GameExited;
        _log.Info(gameExited
            ? "Showing the tracked BFV exit confirmation."
            : "Showing the control-disconnect confirmation.");
        UiMessageBox.Show(this,
            Loc.T(gameExited
                ? "Battlefield V 已退出。\n\n启动器已返回启动页。请重新启动游戏。"
                : "与游戏的控制连接已断开。\n\n启动器已返回启动页。请完全退出 Battlefield V 并重新启动游戏。"),
            Loc.T(gameExited ? "游戏已退出" : "控制连接已断开"),
            MessageBoxButtons.OK,
            gameExited ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void ReturnToStartAfterRuntimeLoss()
    {
        if (_closing || IsDisposed || _tabs is null)
            return;

        if (_featureUiShown)
        {
            SetFeatureUi(false);
            return;
        }

        if (!ReferenceEquals(_tabs.SelectedTab, _startTab) &&
            _tabs.TabPages.Contains(_startTab))
        {
            _navigationHistory.Clear();
            SelectTab(_startTab);
        }

        UpdateStatusLabels();
    }

    private void BeginRuntimeSession()
    {
        _runtimeSessionVersion++;
        _runtimeSessionNoticeState = RuntimeSessionNoticeState.Active;
        _pendingControlLossDeadlineTicks = 0;
    }

    private void MarkRuntimeSessionEndedSilently()
    {
        _runtimeSessionNoticeState = RuntimeSessionNoticeState.None;
        _pendingControlLossDeadlineTicks = 0;
    }

    private void SuppressTrackedGameExitNotice()
    {
        _suppressedGameExitFor = _game;
    }

    private void RestoreTrackedGameExitNoticeIfAlive()
    {
        if (_game is not null && !HasProcessExited(_game))
            _suppressedGameExitFor = null;
    }

    /// <summary>
    /// Tracks the fallback process shown by the status bar when no managed game
    /// session exists. This process is not used for launcher exit confirmation;
    /// it only keeps the displayed PID from remaining stale after it exits.
    /// </summary>
    private void ObserveRunningGame(int pid)
    {
        if (_game is not null)
            return;
        if (_observedGame is not null)
        {
            if (_observedGame.Id == pid)
                return;
            ClearObservedGame();
        }

        Process process;
        try
        {
            process = Process.GetProcessById(pid);
        }
        catch
        {
            return;
        }

        _observedGame = process;
        try
        {
            _observedGameExitWatcher.Watch(process);
        }
        catch (Exception ex)
        {
            _log.Warn($"Could not arm BFV exit notifications for observed PID {pid}: {ex.Message}");
        }
        _observedGameExitWatcher.PollForExit();
    }

    private void ClearObservedGame()
    {
        var process = _observedGame;
        _observedGame = null;
        _observedGameExitWatcher.Clear();
        if (process is not null)
        {
            try { process.Dispose(); } catch { }
        }
    }

    private void HandleObservedGameExited(int pid)
    {
        if (_closing || IsDisposed)
            return;
        var observed = _observedGame;
        if (observed is null || observed.Id != pid)
            return;

        _log.Info($"Observed BFV exited (PID {pid}).");
        ClearObservedGame();
        if (_game is null)
            UpdateStatusLabels();
    }
}
