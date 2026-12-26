using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmNcHitTest = 0x0084;
    private const int HtClient = 1;
    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int WmNcLButtonDown = 0x00A1;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int GwlExStyle = -20;
    private const long WsExComposited = 0x02000000L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoRedraw = 0x0008;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint AtomicFrameWindowPosFlags =
        SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoRedraw | SwpNoActivate | SwpFrameChanged;

    private TableLayoutPanel _header = null!;
    private FlowLayoutPanel _actionBar = null!;
    private UiWindowButton _minimizeWindowButton = null!;
    private UiWindowButton _maximizeWindowButton = null!;
    private UiWindowButton _closeWindowButton = null!;
    private readonly System.Windows.Forms.Timer _backdropRefreshTimer = new() { Interval = 120 };
    private bool _interactiveSizeMove;
    private bool _backdropRenderInFlight;
    private bool _atomicFrameComposited;
    private bool _atomicFrameUnavailableLogged;
    private CancellationTokenSource? _uiCacheWarmCancellation;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

    private Control BuildTitleBar()
    {
        // The traditional title bar and brand block are intentionally removed.
        // A transparent HUD command rail keeps window dragging and the window
        // buttons available while the background image stays visible globally.
        var rail = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 36,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rail.Paint += (_, e) =>
        {
            var scale = Math.Max(1f, DeviceDpi / 96f);
            var y = rail.ClientSize.Height - 1;
            using var line = new Pen(Color.FromArgb(82, UiTheme.CardBorder), 1f);
            using var accent = new Pen(UiTheme.Accent, 1f);
            e.Graphics.DrawLine(line, 10, y, rail.ClientSize.Width - 10, y);
            e.Graphics.DrawLine(accent, 10, y, 10 + Math.Min(96f * scale, rail.ClientSize.Width - 20), y);
            var notchX = 10 + Math.Min(96f * scale, rail.ClientSize.Width - 20) + 8f * scale;
            if (notchX + 6f * scale < rail.ClientSize.Width - 10)
            {
                e.Graphics.DrawLine(accent, notchX, y, notchX + 4f * scale, y);
                e.Graphics.DrawLine(line, notchX + 8f * scale, y, rail.ClientSize.Width - 10, y);
            }
        };

        _actionBar = BuildActionBar();
        rail.Controls.Add(_actionBar, 0, 0);

        _minimizeWindowButton = new UiWindowButton(UiWindowButtonKind.Minimize);
        _minimizeWindowButton.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _maximizeWindowButton = new UiWindowButton(UiWindowButtonKind.Maximize);
        _maximizeWindowButton.Click += (_, _) => ToggleMaximize();
        _closeWindowButton = new UiWindowButton(UiWindowButtonKind.Close);
        _closeWindowButton.Click += (_, _) => Close();

        var windowButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 8, 2),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        windowButtons.Controls.Add(_minimizeWindowButton);
        windowButtons.Controls.Add(_maximizeWindowButton);
        windowButtons.Controls.Add(_closeWindowButton);

        EnableWindowDrag(rail);
        EnableWindowDrag(_actionBar);

        rail.Controls.Add(windowButtons, 1, 0);
        _header = rail;
        RefreshWindowButtonAccessibility();
        return rail;
    }

    private FlowLayoutPanel BuildActionBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0)
        };

        _returnToMainButton = MakeTopButton("返回主菜单");
        _returnToMainButton.Visible = false;
        _returnToMainButton.Click += async (_, _) => await ReturnToMainMenuAsync();
        _returnToStartButton = MakeTopButton("返回启动页");
        _returnToStartButton.Visible = false;
        _returnToStartButton.Click += async (_, _) => await ReturnToStartAsync();
        _backButton = MakeTopButton("返回");
        _backButton.Visible = false;
        _backButton.Click += async (_, _) => await ReturnToPreviousPageAsync();
        _openConsoleButton = MakeTopButton("控制台");
        _openConsoleButton.Visible = false;
        _openConsoleButton.Click += (_, _) => ShowFeaturePage(PageIds.Console);
        _closeRoomTopButton = MakeTopButton("关闭房间");
        _closeRoomTopButton.Visible = false;
        _closeRoomTopButton.Click += async (_, _) => await CloseHostedRoomAsync();
        _returnRoomTopButton = MakeTopButton("返回房间控制台");
        _returnRoomTopButton.Visible = false;
        _returnRoomTopButton.Click += (_, _) => ReturnToHostedRoom();

        bar.Controls.Add(_closeRoomTopButton);
        bar.Controls.Add(_backButton);
        bar.Controls.Add(_returnRoomTopButton);
        bar.Controls.Add(_returnToMainButton);
        bar.Controls.Add(_openConsoleButton);
        bar.Controls.Add(_returnToStartButton);
        _actionBar = bar;
        return bar;
    }

    private static Button MakeTopButton(string text)
    {
        var button = new UiButton { Text = text };
        UiTheme.StyleStandardButton(button);
        return button;
    }

    private void EnableWindowDrag(Control control)
    {
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left)
                return;
            if (e.Clicks >= 2)
            {
                ToggleMaximize();
                return;
            }
            BeginWindowDrag();
        };
    }

    private void BeginWindowDrag()
    {
        if (WindowState == FormWindowState.Maximized)
        {
            var screen = Screen.FromHandle(Handle);
            var cursor = Cursor.Position;
            var restore = RestoreBounds;
            var width = Math.Max(MinimumSize.Width, restore.Width);
            var height = Math.Max(MinimumSize.Height, restore.Height);
            var area = screen.WorkingArea;
            var ratio = Math.Clamp(
                (cursor.X - area.Left) / (double)Math.Max(1, area.Width),
                0.08,
                0.92);
            WindowState = FormWindowState.Normal;
            var left = Math.Clamp(
                cursor.X - (int)(width * ratio),
                area.Left - width + 120,
                area.Right - 120);
            var top = Math.Clamp(
                cursor.Y - (int)(16 * DeviceDpi / 96f),
                area.Top,
                area.Bottom - 60);
            Location = new Point(left, top);
        }

        if (WindowState != FormWindowState.Normal)
            return;

        ReleaseCapture();
        SendMessage(Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
    }

    private void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Minimized)
            return;

        if (WindowState == FormWindowState.Maximized)
        {
            WindowState = FormWindowState.Normal;
            return;
        }

        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
        WindowState = FormWindowState.Maximized;
    }

    private void RefreshWindowChromeState()
    {
        if (_maximizeWindowButton is null)
            return;

        var maximized = WindowState == FormWindowState.Maximized;
        var wantedPadding = maximized ? Padding.Empty : new Padding(6);
        if (Padding != wantedPadding)
            Padding = wantedPadding;

        var kind = maximized ? UiWindowButtonKind.Restore : UiWindowButtonKind.Maximize;
        if (_maximizeWindowButton.Kind != kind)
        {
            _maximizeWindowButton.Kind = kind;
            _maximizeWindowButton.Invalidate();
            RefreshWindowButtonAccessibility();
        }
    }

    private void UpdateMaximizedBounds()
    {
        if (IsHandleCreated && WindowState == FormWindowState.Normal)
            MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
    }

    /// <summary>
    /// Enables whole-window offscreen composition only for the short batch that
    /// switches or gates pages. Per-control double buffering cannot stop
    /// separate child windows from presenting in different frames; keeping
    /// WS_EX_COMPOSITED for this batch makes the finished page appear at once.
    /// The style is removed on Application.Idle, after all invalidations from
    /// the switch have been painted, so ordinary repaint and interactive resize
    /// keep the cheaper path.
    /// </summary>
    private void BeginAtomicUiFrame()
    {
        if (_closing || IsDisposed || !IsHandleCreated)
            return;

        if (!_atomicFrameComposited)
        {
            if (!TrySetWindowComposited(true))
            {
                if (!_atomicFrameUnavailableLogged)
                {
                    _atomicFrameUnavailableLogged = true;
                    _log.Warn("Could not enable whole-window composition for page transitions; using per-control painting.");
                }
                return;
            }

            _atomicFrameComposited = true;
        }

        // Re-add the handler so a newer transition keeps composition enabled
        // until the message queue drains again.
        Application.Idle -= OnAtomicUiFrameIdle;
        Application.Idle += OnAtomicUiFrameIdle;
    }

    private void OnAtomicUiFrameIdle(object? sender, EventArgs e)
    {
        Application.Idle -= OnAtomicUiFrameIdle;
        if (!_atomicFrameComposited)
            return;

        _atomicFrameComposited = false;
        if (!_closing && !IsDisposed && IsHandleCreated)
            TrySetWindowComposited(false);
    }

    private void StopAtomicUiFrameCompositing()
    {
        Application.Idle -= OnAtomicUiFrameIdle;
        if (!_atomicFrameComposited)
            return;

        _atomicFrameComposited = false;
        if (!IsDisposed && IsHandleCreated)
            TrySetWindowComposited(false);
    }

    private bool TrySetWindowComposited(bool enabled)
    {
        if (!IsHandleCreated || IsDisposed)
            return false;

        var style = GetWindowLongPtr(Handle, GwlExStyle).ToInt64();
        var updated = enabled ? style | WsExComposited : style & ~WsExComposited;
        if (updated != style)
        {
            SetWindowLongPtr(Handle, GwlExStyle, new IntPtr(updated));
            if (!SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, AtomicFrameWindowPosFlags))
            {
                SetWindowLongPtr(Handle, GwlExStyle, new IntPtr(style));
                return false;
            }
        }

        var observed = GetWindowLongPtr(Handle, GwlExStyle).ToInt64();
        return ((observed & WsExComposited) != 0) == enabled;
    }

    private void InitializeBackdropRefresh()
    {
        _backdropRefreshTimer.Tick += (_, _) =>
        {
            _backdropRefreshTimer.Stop();
            RequestBackdropRefresh();
        };
    }

    private void ShutdownBackdropRefresh()
    {
        _backdropRefreshTimer.Stop();
        _backdropRefreshTimer.Dispose();
    }

    private void ScheduleBackdropRefresh()
    {
        if (_closing || IsDisposed)
            return;

        var size = ClientSize;
        if (size.Width <= 0 || size.Height <= 0 || LauncherBackdrop.IsCurrent(size))
        {
            _backdropRefreshTimer.Stop();
            return;
        }

        _backdropRefreshTimer.Stop();
        _backdropRefreshTimer.Start();
    }

    private void RequestBackdropRefresh()
    {
        if (_closing || IsDisposed || _backdropRenderInFlight)
            return;

        var size = ClientSize;
        if (size.Width <= 0 || size.Height <= 0 || LauncherBackdrop.IsCurrent(size))
            return;

        _backdropRenderInFlight = true;
        _ = RefreshBackdropAsync(size);
    }

    private async Task RefreshBackdropAsync(Size size)
    {
        Bitmap? rendered = null;
        var renderedOk = false;
        try
        {
            // GDI+ rendering is the expensive part; keep it off the UI thread
            // so repeated or large-window resizes never freeze the message loop.
            rendered = await Task.Run(() => LauncherBackdrop.Render(size));
            renderedOk = true;
            if (_closing || IsDisposed)
                return;
            if (ClientSize != size)
                return;

            LauncherBackdrop.Publish(rendered, size);
            rendered = null;
            Invalidate(true);
            ScheduleUiCacheWarm();
        }
        catch (Exception ex)
        {
            if (!_closing)
                _log.Warn("Could not refresh the backdrop cache: " + ex.Message);
        }
        finally
        {
            rendered?.Dispose();
            _backdropRenderInFlight = false;

            // 只有成功拿到渲染结果且尺寸已在过程中再次变化时才重试；
            // 渲染失败时保留预览缓存，等待下一次真实尺寸变化，避免无限重试。
            if (renderedOk && !_closing && !IsDisposed && !_interactiveSizeMove)
            {
                var current = ClientSize;
                if (current.Width > 0 && current.Height > 0 &&
                    !LauncherBackdrop.IsCurrent(current))
                {
                    ScheduleBackdropRefresh();
                }
            }
        }
    }

    private void RefreshWindowButtonAccessibility()
    {
        if (_minimizeWindowButton is null)
            return;

        _minimizeWindowButton.AccessibleName = Loc.T("最小化");
        _maximizeWindowButton.AccessibleName = Loc.T(
            _maximizeWindowButton.Kind == UiWindowButtonKind.Restore ? "还原" : "最大化");
        _closeWindowButton.AccessibleName = Loc.T("关闭");
    }

    private void UpdateNavigationChrome()
    {
        if (_returnToStartButton is null || _tabs is null)
            return;

        var selected = _tabs.SelectedTab;
        var onMainMenu = ReferenceEquals(selected, _mainMenuTab);
        var onRoomConsole = ReferenceEquals(selected, _pages.Find(PageIds.RoomConsole)?.View);
        var onConsole = ReferenceEquals(selected, _pages.Find(PageIds.Console)?.View);
        var onRotation = ReferenceEquals(selected, _pages.Find(PageIds.Rotation)?.View);
        var onServerSettings = ReferenceEquals(selected, _pages.Find(PageIds.ServerSettings)?.View);
        var onBotBehavior = ReferenceEquals(selected, _pages.Find(PageIds.BotBehavior)?.View);
        var onLanSetup = ReferenceEquals(selected, _pages.Find(PageIds.LanSetup)?.View);
        var onLanRoom = ReferenceEquals(selected, _pages.Find(PageIds.LanRoom)?.View);
        var hosting = _roomSession.Current is not null;
        var joined = _joinedRoom.Current;
        var lanJoined = _lanJoinedRoom.Current;
        var lanHosting = _lanSession.Current is not null;
        var showCloseRoom = (_featureUiShown && hosting && onRoomConsole) ||
                            (_featureUiShown && lanHosting && (onLanRoom || onLanSetup));
        var showReturnRoom = (_featureUiShown && hosting && (onConsole || onRotation || onServerSettings || onBotBehavior)) ||
                             (_featureUiShown && lanHosting && (onRotation || onServerSettings || onConsole || onBotBehavior));
        var previous = _navigationHistory.Count > 0 ? _navigationHistory.Peek() : null;
        var previousIsMainMenu = previous is not null && ReferenceEquals(previous, _mainMenuTab);
        var onRoomControl = onRoomConsole || onLanRoom;
        var showReturnMain = _featureUiShown && !onMainMenu && !showCloseRoom && !showReturnRoom && !previousIsMainMenu;
        // Only the main menu keeps the launch-page exit. Every other page gets a
        // contextual back button; room control pages use "关闭房间" instead, and
        // when the main menu is the previous page the dedicated main-menu
        // button would be redundant.
        var showReturnStart = _featureUiShown && onMainMenu;
        var showBack = !onMainMenu && !onRoomControl && !showCloseRoom && previous is not null;
        var showOpenConsole = _featureUiShown &&
                              (joined?.State == JoinedRoomState.JoinRequested ||
                               lanJoined?.State == LanJoinedRoomState.JoinRequested) &&
                              !onConsole;
        _returnToMainButton.Visible = showReturnMain;
        _returnToStartButton.Visible = showReturnStart;
        _backButton.Visible = showBack;
        _openConsoleButton.Visible = showOpenConsole;
        _closeRoomTopButton.Visible = showCloseRoom;
        _returnRoomTopButton.Visible = showReturnRoom;
        // The transparent HUD rail and its window buttons always stay in place;
        // only the contextual navigation buttons appear or disappear. Directory
        // refresh and tonga:// link entry live on the online room list page.
    }

    private async Task ReturnToPreviousPageAsync()
    {
        if (_tabs is null)
            return;

        var current = _tabs.SelectedTab;
        var previous = _navigationHistory.Count > 0 ? _navigationHistory.Peek() : null;
        var returningToOnlineDetail = previous is not null &&
                                      ReferenceEquals(previous, _pages.Find(PageIds.OnlineRoomDetail)?.View);
        var returningToLanDetail = previous is not null &&
                                   ReferenceEquals(previous, _pages.Find(PageIds.LanRoomDetail)?.View);
        var returningToJoinedRoomDetail =
            (_joinedRoom.Current is not null && returningToOnlineDetail) ||
            (_lanJoinedRoom.Current is not null && returningToLanDetail);
        if (HasJoinedRoom && !returningToJoinedRoomDetail && !await ConfirmLeaveJoinedRoomAsync())
        {
            return;
        }
        while (_navigationHistory.Count > 0)
        {
            var target = _navigationHistory.Pop();
            if (target is null || target.IsDisposed || ReferenceEquals(target, current))
                continue;
            if (!_tabs.TabPages.Contains(target))
                continue;

            var page = _pages.FindByView(target);
            if (page is not null)
            {
                if (page.IsFeaturePage && !_featureUiShown)
                    continue;
                if (!page.CanEnter(out _))
                    continue;
            }

            _navigatingBack = true;
            try
            {
                SelectTab(target);
            }
            finally
            {
                _navigatingBack = false;
            }
            return;
        }

        // No reachable history remains: hide the back button immediately.
        UpdateNavigationChrome();
    }

    private void ReturnToHostedRoom()
    {
        if (_lanSession.Current is not null)
            ShowFeaturePage(PageIds.LanRoom);
        else
            ShowFeaturePage(PageIds.RoomConsole);
    }

    private async Task<bool> ConfirmLeaveJoinedRoomAsync()
    {
        if (!HasJoinedRoom)
            return true;

        if (UiMessageBox.Show(this,
                Loc.T("确定要退出当前房间吗？\n\nBFV 不会被关闭。"),
                Loc.T("退出房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return false;
        }

        await LeaveJoinedRoomAsync();
        return true;
    }

    private async Task LeaveJoinedRoomAsync()
    {
        var online = _joinedRoom.Current;
        var lan = _lanJoinedRoom.Current;
        if (online is null && lan is null)
            return;

        if (online is not null)
            _joinedRoom.BeginLeaving();
        if (lan is not null)
            _lanJoinedRoom.BeginLeaving();
        await TryReturnGameToLobbyAsync();
        if (online is not null)
            _joinedRoom.Clear();
        if (lan is not null)
            _lanJoinedRoom.Clear();
        _roomRoster.Clear();
        _log.Info(lan is not null ? "Joined LAN room session closed." : "Joined room session closed.");
    }

    private bool HasJoinedRoom => _joinedRoom.Current is not null || _lanJoinedRoom.Current is not null;

    private async Task CloseHostedRoomAsync()
    {
        var selected = _tabs?.SelectedTab;
        var onLanPage = ReferenceEquals(selected, _pages.Find(PageIds.LanRoom)?.View) ||
                        ReferenceEquals(selected, _pages.Find(PageIds.LanSetup)?.View);
        if (onLanPage)
        {
            await CloseLanHostedRoomAsync();
            return;
        }

        if (_roomSession.Current is null)
        {
            ShowFeaturePage(PageIds.MainMenu);
            return;
        }

        if (UiMessageBox.Show(this,
                Loc.T("关闭房间将断开当前对局并让 BFV 返回大厅，同时结束启动器侧房主控制。BFV 不会被关闭。继续？"),
                Loc.T("关闭房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await TryReturnGameToLobbyAsync();
        _roomSession.Clear();
        _roomRoster.Clear();
        _log.Info("Hosted room session closed from the room console.");
        ShowFeaturePage(PageIds.MainMenu);
    }

    private async Task CloseLanHostedRoomAsync()
    {
        if (_lanSession.Current is null)
        {
            ShowFeaturePage(PageIds.MainMenu);
            return;
        }

        if (UiMessageBox.Show(this,
                Loc.T("关闭房间将停止局域网广播、断开当前对局并让 BFV 返回大厅，同时结束启动器侧房主控制。BFV 不会被关闭。继续？"),
                Loc.T("关闭房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await TryReturnGameToLobbyAsync();
        var stopped = _lanSession.RequestClose();
        _log.Info(stopped
            ? "LAN room broadcast stopped and host session closed."
            : "LAN room host session closed without an active broadcast.");
        ShowFeaturePage(PageIds.MainMenu);
    }

    private async Task TryReturnGameToLobbyAsync()
    {
        // Let an already-sent map/rules operation settle before disconnecting
        // the room, otherwise its continuation could restore stale controls.
        try
        {
            await _hostSettingsOperation.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        try
        {
            await SendReturnGameToLobbyAsync();
        }
        finally
        {
            _hostSettingsOperation.Release();
        }
    }

    private async Task SendReturnGameToLobbyAsync()
    {
        var rcon = _rcon;
        if (rcon is null || !rcon.IsAuthenticated)
        {
            _log.Warn("Could not request lobby return because the local control connection is unavailable.");
            return;
        }

        try
        {
            // TONGA answers rejected console commands with an "error" frame.
            // Try the documented BFV command first and fall back to the
            // Key Value form accepted by runtimes that parse consolecmd as a
            // setting assignment. A successful command has no error frame.
            if (await TrySendConsoleCommandAsync(rcon, RconCommands.ReturnToLobby()))
            {
                _log.Info("Requested BFV lobby return with the disconnect console command.");
                return;
            }

            _log.Warn("The runtime rejected the bare disconnect command; retrying with the Key Value form.");
            if (await TrySendConsoleCommandAsync(rcon, RconCommands.ReturnToLobbyKeyValue()))
                _log.Info("Requested BFV lobby return with the disconnect Key Value command.");
            else
                _log.Warn("The runtime rejected both lobby-return command forms; the launcher room will still close.");
        }
        catch (Exception ex)
        {
            _log.Warn("Could not request BFV lobby return: " + ex.Message);
        }
    }

    private async Task<bool> TrySendConsoleCommandAsync(RconClient rcon, System.Text.Json.Nodes.JsonObject command)
    {
        var rejected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnMessage(RconMessage message)
        {
            if (string.Equals(message.Command, "error", StringComparison.OrdinalIgnoreCase))
                rejected.TrySetResult(true);
        }

        rcon.MessageReceived += OnMessage;
        try
        {
            await rcon.SendAsync(command, _lifetime.Token);
            var completed = await Task.WhenAny(
                rejected.Task,
                Task.Delay(TimeSpan.FromMilliseconds(700), _lifetime.Token));
            return completed != rejected.Task;
        }
        finally
        {
            rcon.MessageReceived -= OnMessage;
        }
    }

    private void OnSelectedPageChanged()
    {
        UpdateNavigationChrome();
        if (_switchingPage)
        {
            // SelectTab owns the activation of a programmatic switch: it runs
            // after the suspended layout batch has been resumed and laid out.
            // Activating inside the suspended batch discarded the nested
            // AutoSize layouts requested by OnActivated.
            return;
        }

        var selected = _tabs.SelectedTab;
        if (selected is not null)
            PreparePageForDisplay(selected);
        if (selected is not null && _deferredLanguagePages.Remove(selected))
            UiLocalization.PerformLayoutTree(selected);
        else
            selected?.PerformLayout();

        _pages.NotifySelectedView(selected);
    }

    /// <summary>
    /// Asks a worker to render the visible card surfaces and map tiles for the
    /// current DPI. The UI thread only collects immutable keys, publishes
    /// finished bitmaps and invalidates; it never waits for the renders.
    /// </summary>
    private void ScheduleUiCacheWarm()
    {
        if (_closing || IsDisposed || !_shellInitialized || _interactiveSizeMove)
            return;

        var previous = _uiCacheWarmCancellation;
        var cancellation = new CancellationTokenSource();
        _uiCacheWarmCancellation = cancellation;
        previous?.Cancel();

        var dpi = UiFonts.ActiveDpi;
        var cardKeys = new HashSet<CardOverlayKey>();
        if (_header is { IsDisposed: false })
            CollectVisibleCardOverlayKeys(_header, cardKeys);
        if (_statusStrip is { IsDisposed: false })
            CollectVisibleCardOverlayKeys(_statusStrip, cardKeys);
        if (_tabs?.SelectedTab is { IsDisposed: false } selected &&
            selected.Visible)
        {
            CollectVisibleCardOverlayKeys(selected, cardKeys);
        }
        if (_startPageCanvas is { IsDisposed: false, Visible: true })
            _startPageCanvas.CollectOverlayCacheKeys(cardKeys);

        var thumbnailRequests = new List<MapThumbnailCache.TileRequest>();
        if (_featureUiShown && MapCatalog.KnownMaps.Length > 0)
        {
            var scale = Math.Max(1f, dpi / 96f);
            var height = Math.Max(2, (int)Math.Round(
                ServerListPainter.ThumbnailHeightLogical * scale));
            var width = Math.Max(2, (int)Math.Round(height * 16.0 / 9.0));
            foreach (var map in MapCatalog.KnownMaps)
                thumbnailRequests.Add(new MapThumbnailCache.TileRequest(map, width, height));
        }
        if (_tabs?.SelectedTab is { IsDisposed: false, Visible: true } visiblePage)
            CollectVisibleTileRequests(visiblePage, thumbnailRequests);

        if (cardKeys.Count == 0 && thumbnailRequests.Count == 0)
        {
            if (ReferenceEquals(_uiCacheWarmCancellation, cancellation))
                _uiCacheWarmCancellation = null;
            cancellation.Dispose();
            return;
        }

        _ = WarmUiCachesAsync(
            cancellation,
            dpi,
            new List<CardOverlayKey>(cardKeys),
            thumbnailRequests);
    }

    private static void CollectVisibleCardOverlayKeys(
        Control root,
        HashSet<CardOverlayKey> keys)
    {
        if (root.IsDisposed || !root.Visible)
            return;

        if (root is LauncherCardPanel card)
        {
            var key = card.GetOverlayCacheKey();
            if (key.Width > 2 && key.Height > 2)
                keys.Add(key);
        }

        foreach (Control child in root.Controls)
            CollectVisibleCardOverlayKeys(child, keys);
    }

    private static void CollectVisibleTileRequests(
        Control root,
        ICollection<MapThumbnailCache.TileRequest> requests)
    {
        if (root.IsDisposed || !root.Visible)
            return;

        if (root is RotationPreviewControl preview)
            preview.CollectTileRequests(requests);

        foreach (Control child in root.Controls)
            CollectVisibleTileRequests(child, requests);
    }

    private async Task WarmUiCachesAsync(
        CancellationTokenSource cancellation,
        int dpi,
        IReadOnlyList<CardOverlayKey> cardKeys,
        IReadOnlyList<MapThumbnailCache.TileRequest> thumbnailRequests)
    {
        var token = cancellation.Token;
        var renderedCards = new List<RenderedCardOverlay>();
        try
        {
            try
            {
                if (cardKeys.Count > 0)
                {
                    renderedCards = await Task.Run(
                        () => CardOverlayCache.RenderMissing(cardKeys, token),
                        token);
                }
                if (thumbnailRequests.Count > 0)
                {
                    await Task.Run(
                        () => MapThumbnailCache.Prewarm(thumbnailRequests, token),
                        token);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                CardOverlayCache.DiscardRendered(renderedCards);
                return;
            }
            catch (Exception ex)
            {
                CardOverlayCache.DiscardRendered(renderedCards);
                if (!_closing)
                    _log.Warn("UI cache prewarm failed: " + ex.Message);
                return;
            }

            if (_closing || IsDisposed || DeviceDpi != dpi)
            {
                CardOverlayCache.DiscardRendered(renderedCards);
                return;
            }

            CardOverlayCache.PublishRendered(renderedCards);
            renderedCards.Clear();
            InvalidateVisibleShell();
            _log.Info(
                $"UI cache prewarm finished: DeviceDpi={dpi}, cards={cardKeys.Count}, tiles={thumbnailRequests.Count}.");
        }
        finally
        {
            if (ReferenceEquals(_uiCacheWarmCancellation, cancellation))
                _uiCacheWarmCancellation = null;
            cancellation.Dispose();
        }
    }

    private void ShutdownUiCacheWarm()
    {
        var cancellation = _uiCacheWarmCancellation;
        _uiCacheWarmCancellation = null;
        try { cancellation?.Cancel(); } catch (ObjectDisposedException) { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshWindowChromeState();
        if (!_interactiveSizeMove)
            ScheduleBackdropRefresh();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (_maximizeWindowButton is not null)
            UpdateMaximizedBounds();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (WindowState == FormWindowState.Normal)
        {
            // Transparent children invoke the form paint for every leaf clip;
            // only draw the 1px window frame when the clip can touch it.
            var clip = e.ClipRectangle;
            var bounds = ClientRectangle;
            if (clip.Left >= 1 && clip.Top >= 1 &&
                clip.Right <= bounds.Width - 1 && clip.Bottom <= bounds.Height - 1)
            {
                return;
            }

            using var border = new Pen(Color.FromArgb(128, UiTheme.CardBorder), 1f);
            e.Graphics.DrawRectangle(border, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
            using var accent = new Pen(Color.FromArgb(190, UiTheme.Accent), 1f);
            var corner = (int)Math.Round(26f * DeviceDpi / 96f);
            e.Graphics.DrawLine(accent, 0, 0, Math.Min(corner, ClientSize.Width), 0);
            e.Graphics.DrawLine(accent, 0, 0, 0, Math.Min(corner, ClientSize.Height));
            e.Graphics.DrawLine(accent, Math.Max(0, ClientSize.Width - 1 - corner), ClientSize.Height - 1, ClientSize.Width - 1, ClientSize.Height - 1);
            e.Graphics.DrawLine(accent, ClientSize.Width - 1, Math.Max(0, ClientSize.Height - 1 - corner), ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmGetMinMaxInfo)
        {
            base.WndProc(ref m);
            if (m.LParam != IntPtr.Zero && IsHandleCreated)
            {
                var info = Marshal.PtrToStructure<MinMaxInfo>(m.LParam);
                var workingArea = Screen.FromHandle(Handle).WorkingArea;
                info.MaxTrackSize = new Point(
                    Math.Max(MinimumSize.Width, workingArea.Width),
                    Math.Max(MinimumSize.Height, workingArea.Height));
                Marshal.StructureToPtr(info, m.LParam, false);
            }
            return;
        }

        if (m.Msg == WmNcHitTest)
        {
            base.WndProc(ref m);
            if (m.Result.ToInt32() == HtClient && WindowState == FormWindowState.Normal)
            {
                var x = (short)(m.LParam.ToInt64() & 0xFFFF);
                var y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                var point = PointToClient(new Point(x, y));
                var hit = HitTestResizeBorder(point);
                if (hit != HtClient)
                    m.Result = (IntPtr)hit;
            }
            return;
        }

        if (m.Msg == WmEnterSizeMove)
        {
            _interactiveSizeMove = true;
            UiInteractiveResize.Begin();
            _backdropRefreshTimer.Stop();
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == WmExitSizeMove)
        {
            base.WndProc(ref m);
            _interactiveSizeMove = false;
            UiInteractiveResize.End();
            CardOverlayCache.ClearPreviews();
            RequestBackdropRefresh();
            ScheduleUiCacheWarm();
            return;
        }

        base.WndProc(ref m);
    }

    private int HitTestResizeBorder(Point point)
    {
        var bounds = ClientRectangle;
        var border = Padding;
        var left = border.Left > 0 && point.X < border.Left;
        var right = border.Right > 0 && point.X >= bounds.Width - border.Right;
        var top = border.Top > 0 && point.Y < border.Top;
        var bottom = border.Bottom > 0 && point.Y >= bounds.Height - border.Bottom;

        if (top && left)
            return HtTopLeft;
        if (top && right)
            return HtTopRight;
        if (bottom && left)
            return HtBottomLeft;
        if (bottom && right)
            return HtBottomRight;
        if (left)
            return HtLeft;
        if (right)
            return HtRight;
        if (top)
            return HtTop;
        if (bottom)
            return HtBottom;
        return HtClient;
    }
}
