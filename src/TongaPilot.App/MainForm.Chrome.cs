using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

public sealed partial class MainForm
{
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

    private TableLayoutPanel _header = null!;
    private FlowLayoutPanel _actionBar = null!;
    private UiWindowButton _minimizeWindowButton = null!;
    private UiWindowButton _maximizeWindowButton = null!;
    private UiWindowButton _closeWindowButton = null!;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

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
        _returnToMainButton.Click += (_, _) => ReturnToMainMenu();
        _returnToStartButton = MakeTopButton("返回启动页");
        _returnToStartButton.Visible = false;
        _returnToStartButton.Click += async (_, _) => await ReturnToStartAsync();
        _closeRoomTopButton = MakeTopButton("关闭房间");
        _closeRoomTopButton.Visible = false;
        _closeRoomTopButton.Click += (_, _) => CloseHostedRoom();
        _returnRoomTopButton = MakeTopButton("返回房间控制台");
        _returnRoomTopButton.Visible = false;
        _returnRoomTopButton.Click += (_, _) => ShowFeaturePage(PageIds.RoomConsole);
        _openLinkTopButton = MakeTopButton("打开 TONGA 链接...");
        _openLinkTopButton.Visible = false;
        _openLinkTopButton.Click += async (_, _) =>
        {
            if (_pages.Find<ITongaLinkHandler>() is { } linkHandler)
                await linkHandler.OpenLinkPromptAsync();
        };
        _refreshTopButton = MakeTopButton("刷新目录");
        _refreshTopButton.Visible = false;
        _refreshTopButton.Click += async (_, _) =>
        {
            if (_pages.Find<IOnlineDirectoryController>() is { } directoryController)
                await directoryController.RefreshAsync(userInitiated: true);
        };

        bar.Controls.Add(_closeRoomTopButton);
        bar.Controls.Add(_returnRoomTopButton);
        bar.Controls.Add(_returnToMainButton);
        bar.Controls.Add(_returnToStartButton);
        bar.Controls.Add(_openLinkTopButton);
        bar.Controls.Add(_refreshTopButton);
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

        if (!maximized && IsHandleCreated)
            MaximizedBounds = Screen.FromControl(this).WorkingArea;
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
        var onSettings = ReferenceEquals(selected, _settingsTab);
        var onRoomConsole = ReferenceEquals(selected, _pages.Find(PageIds.RoomConsole)?.View);
        var onConsole = ReferenceEquals(selected, _pages.Find(PageIds.Console)?.View);
        var hosting = _roomSession.Current is not null;
        var showCloseRoom = _featureUiShown && hosting && onRoomConsole;
        var showReturnRoom = _featureUiShown && hosting && onConsole;
        var showReturnMain = _featureUiShown && !onMainMenu && !showCloseRoom && !showReturnRoom;
        var showReturnStart = (_featureUiShown || onSettings) && !showCloseRoom && !showReturnRoom;
        _returnToMainButton.Visible = showReturnMain;
        _returnToStartButton.Visible = showReturnStart;
        _closeRoomTopButton.Visible = showCloseRoom;
        _returnRoomTopButton.Visible = showReturnRoom;
        _openLinkTopButton.Visible = _featureUiShown;
        _refreshTopButton.Visible = _featureUiShown;
        _refreshTopButton.Enabled = _featureUiShown &&
                                    _pages.Find<IOnlineDirectoryController>()?.IsBusy != true;
        // The transparent HUD rail and its window buttons always stay in place;
        // only the contextual navigation buttons appear or disappear.
    }

    private void CloseHostedRoom()
    {
        if (_roomSession.Current is null)
        {
            ShowFeaturePage(PageIds.MainMenu);
            return;
        }

        if (UiMessageBox.Show(this,
                Loc.T("关闭房间将结束当前房主控制并返回主菜单。BFV 不会被关闭。继续？"),
                Loc.T("关闭房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _roomSession.Clear();
        _log.Info("Hosted room session closed from the room console.");
        ShowFeaturePage(PageIds.MainMenu);
    }

    private void OnSelectedPageChanged()
    {
        UpdateNavigationChrome();
        var selected = _tabs.SelectedTab;
        if (selected is not null && _deferredLanguagePages.Remove(selected))
            UiLocalization.PerformLayoutTree(selected);
        else
            selected?.PerformLayout();
        _pages.NotifySelectedView(selected);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshWindowChromeState();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (WindowState == FormWindowState.Normal && IsHandleCreated && _maximizeWindowButton is not null)
            MaximizedBounds = Screen.FromControl(this).WorkingArea;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (WindowState == FormWindowState.Normal)
        {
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
