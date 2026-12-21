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
    private const string InjectionReadyModuleName = "Extension.Twinkle.Codec.dll";
    private const int RoutineRconPushLogIntervalSeconds = 60;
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
    private CancellationTokenSource? _launchWaitCts;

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

        _log.Info("Cancel requested while waiting for BFV and Tonga.dll injection.");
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
            var launched = false;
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

                _log.Info($"BFV is already running (PID {running.Pid}, Tonga.dll=" +
                          $"{DescribeTongaState(running.TongaModuleState)}, EAAC={eaacActive}).");
            }

            if (process is null)
            {
                if (!ResolveGamePathForLaunch())
                    return false;
                if (!EnsureRuntimeDllPath())
                    return false;
                if (!EnsureRconPasswordForLaunch())
                    return false;

                var disable = EaacBypass.Disable(_gamePath!);
                _log.Info(disable.Message);
                if (!disable.UsableForLaunch)
                {
                    ShowEaacDisableFailure(disable);
                    return false;
                }

                SetStartPageStatus("EAAC 已临时处理，正在启动 BFV...");
                try
                {
                    // TONGA - Start Game:
                    //   ShellExecuteA(0, "open", bfv.exe, "", "", SW_HIDE)
                    // The direct hidden process hands off to the Steam/EA launch
                    // chain; the real game window is created later by that chain.
                    await Task.Run(() => BfvProcessLauncher.StartLikeTonga(_gamePath!));
                    launched = true;
                    process = null;
                    _game = null;
                    _log.Info("Requested BFV via TONGA-style ShellExecuteA(open, bfv.exe, SW_HIDE, empty working directory).");
                    SetStartPageStatus("已请求启动 BFV，正在等待游戏并注入 Tonga.dll...");
                }
                catch (Exception ex)
                {
                    _log.Error("Could not start bfv.exe: " + ex.Message);
                    RestoreEaac("Game launch request failed", showError: false);
                    UiMessageBox.Show(this,
                        Loc.T("无法启动游戏。\n\n请检查游戏路径和 Steam/EA 登录状态后重试。"),
                        Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
            }
            else
            {
                _game = process;
            }

            if (launched)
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
                    _log.Info("Tonga.dll is already loaded in BFV; skipping injection.");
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

            SetStartPageStatus("Tonga.dll 已就绪，正在连接本地 RCON...");

            if (HasProcessExited(process))
            {
                _log.Error("BFV exited before the TONGA runtime could be attached.");
                UiMessageBox.Show(this, Loc.T("游戏已退出。\n\n请重新启动游戏。"),
                    Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            var port = existingPort ?? await WaitForControlPortAsync(process.Id, _lifetime.Token);
            if (port is null)
            {
                _log.Error("The TONGA remote-control port was not discovered within 30 seconds.");
                UiMessageBox.Show(this,
                    Loc.T("未找到游戏控制端口。\n\n请重启 BFV 后重试。"),
                    Loc.T("启动游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            _controlPort = port.Value;
            if (!await ConnectRconAsync(process.Id, port.Value))
                return false;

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
            UiMessageBox.Show(this, Loc.T("连接游戏失败。\n\n请确认 BFV 正在运行后重试。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            if (!_closing && !IsDisposed)
            {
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

        while (true)
        {
            if (_closing)
                return (null, false, true);
            if (cancellationToken.IsCancellationRequested)
                return (null, false, true);

            var runningGames = BfvLocator.FindAllRunning();
            Process? readyGame = null;
            var waitingKeyParts = new List<string>();

            foreach (var running in runningGames)
            {
                if (running.TongaModuleState == TongaModuleState.Loaded)
                {
                    try
                    {
                        var loadedGame = Process.GetProcessById(running.Pid);
                        _log.Info($"Tonga.dll is already loaded in BFV (PID {running.Pid}).");
                        return (loadedGame, true, false);
                    }
                    catch
                    {
                        // The process disappeared; keep scanning.
                        continue;
                    }
                }

                Process? process = null;
                try
                {
                    process = Process.GetProcessById(running.Pid);
                }
                catch
                {
                    // The process disappeared; keep scanning.
                }

                if (process is null)
                    continue;

                if (running.TongaModuleState == TongaModuleState.Unknown)
                {
                    if (loggedUnknownPids.Add(running.Pid))
                    {
                        _log.Warn($"BFV module list is unreadable for PID {running.Pid}; Tonga.dll and {InjectionReadyModuleName} are unknown.");
                    }

                    waitingKeyParts.Add(running.Pid + ":unknown");
                    process.Dispose();
                    continue;
                }

                if (BfvLocator.HasLoadedModule(process, InjectionReadyModuleName))
                {
                    readyGame = process;
                    break;
                }

                waitingKeyParts.Add(running.Pid + ":" + running.TongaModuleState);
                process.Dispose();
            }

            if (readyGame is not null)
            {
                if (loggedReadyPid != readyGame.Id)
                {
                    loggedReadyPid = readyGame.Id;
                    _log.Info($"{InjectionReadyModuleName} is loaded (PID {readyGame.Id}); attempting Tonga.dll injection.");
                }

                if (DateTime.UtcNow >= nextInjectionAttempt)
                {
                    SetStartPageStatus("BFV 已初始化，正在注入 Tonga.dll...");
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
                            SetStartPageStatus("Tonga.dll 注入暂未成功，正在重试...", StartWarningColor);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (DateTime.UtcNow >= nextFailureLog)
                        {
                            _log.Warn($"Tonga.dll injection attempt failed (PID {readyGame.Id}): {ex.Message}");
                            nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                        }
                    }

                    nextInjectionAttempt = DateTime.UtcNow.AddMilliseconds(500);
                }

                readyGame.Dispose();
                readyGame = null;
            }
            else
            {
                var waitingKey = waitingKeyParts.Count == 0 ? "none" : string.Join(";", waitingKeyParts);
                if (!string.Equals(waitingKey, lastWaitingKey, StringComparison.Ordinal))
                {
                    lastWaitingKey = waitingKey;
                    if (waitingKey == "none")
                    {
                        _log.Info("Waiting for a BFV process to appear after the TONGA-style launch...");
                        SetStartPageStatus("正在等待 Steam/EA 启动 BFV...");
                    }
                    else
                    {
                        _log.Info($"Detected BFV process(es) [{waitingKey}] while waiting for {InjectionReadyModuleName}...");
                        SetStartPageStatus("已检测到 BFV（{0}），正在等待游戏初始化（{1}）...",
                            waitingKey, InjectionReadyModuleName);
                    }
                }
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

        UiMessageBox.Show(this,
            Loc.T("BFV 正在运行，但还没有准备好。\n\n请完全退出 BFV 后，再回到启动页点击“启动游戏”。"),
            Loc.T("需要先退出 BFV"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        var path = _paths.FindRuntimeDll(_dllPathBox.Text);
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
        if (selectedByDialog)
            _settings.TongaDllPathExplicit = true;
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
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var listeners = TcpListenerTable.GetListeningPorts(pid);
            var configPort = _config.TryGetLanEndpointPort();
            var logPort = TongaLogReader.ReadRemoteControlPort(TongaLogReader.FindLatestLog(_paths));

            if (logPort is not null && listeners.Contains(logPort.Value))
                return logPort;
            if (configPort is not null && listeners.Contains(configPort.Value))
                return configPort;
            if (listeners.Count == 1)
                return listeners[0];

            await Task.Delay(700, cancellationToken);
        }

        return null;
    }

    private async Task<bool> ConnectRconAsync(int pid, int port)
    {
        if (_rcon is not null)
        {
            var old = _rcon;
            _rcon = null;
            try { await old.DisposeAsync(); } catch { }
        }

        var host = string.IsNullOrWhiteSpace(_controlHostBox.Text) ? "127.0.0.1" : _controlHostBox.Text.Trim();
        var authTimeoutSeconds = (int)_rconAuthTimeoutNumeric.Value;
        try
        {
            var rcon = await RconClient.ConnectAsync(
                host, port, _config.RconPassword, _lifetime.Token,
                authTimeout: TimeSpan.FromSeconds(authTimeoutSeconds));
            _rcon = rcon;
            _roomRoster.Clear();
            rcon.MessageReceived += message =>
            {
                if (_closing)
                    return;

                _roomRoster.Apply(message);
                LogRconReceivedMessage(message);
            };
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
