using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private string _startStatusSource = "准备就绪。点击“启动游戏”。";
    private object?[] _startStatusArgs = Array.Empty<object?>();
    private Color _startStatusColor = UiTheme.TextPrimary;
    private bool _startStatusFromState = true;

    // 启动页背景图为深色，状态文字使用高亮的前景色。
    private static Color StartOkColor => UiTheme.Success;
    private static Color StartErrorColor => UiTheme.Error;
    private static Color StartWarningColor => UiTheme.Warning;

    private void SetStartPageStatus(string source, params object?[] args)
    {
        SetStartPageStatusCore(source, UiTheme.TextPrimary, false, args);
    }

    private void SetStartPageStatus(string source, Color color, params object?[] args)
    {
        SetStartPageStatusCore(source, color, false, args);
    }

    private void SetStartPageStatusCore(string source, Color color, bool fromState, params object?[] args)
    {
        _startStatusSource = source;
        _startStatusArgs = args;
        _startStatusColor = color;
        _startStatusFromState = fromState;
        RefreshStartStatusText();
    }

    private void RefreshStartStatusText()
    {
        if (_startStatusLabel is null || _startStatusLabel.IsDisposed)
            return;

        _startStatusLabel.Tag = null;
        _startStatusLabel.Text = _startStatusArgs.Length == 0
            ? Loc.T(_startStatusSource)
            : Loc.F(_startStatusSource, _startStatusArgs);
        _startStatusLabel.ForeColor = _startStatusColor;
    }

    private LauncherTabPage BuildStartTab()
    {
        var page = new LauncherTabPage("启动")
        {
            BackColor = Color.Transparent,
            Padding = new Padding(0),
            AutoScroll = true
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(18, 12, 18, 14)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 780));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heroCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(30, 26, 30, 24),
            CardColor = Color.FromArgb(178, 2, 9, 16),
            BorderColor = UiTheme.CardBorder
        };

        var hero = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 8; i++)
            hero.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        hero.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var row = 0;
        hero.Controls.Add(new Label
        {
            Text = "// TONGA-PILOT  //  LAUNCH TERMINAL",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, row++);

        var titleRow = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Anchor = AnchorStyles.Left
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        titleRow.Controls.Add(new Label
        {
            Text = "TONGA-PILOT",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.HeroFont,
            Margin = new Padding(0, 0, 0, 0)
        }, 0, 0);
        titleRow.Controls.Add(new Label
        {
            Text = LauncherVersion.Display,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.DisplaySmallFont,
            Anchor = AnchorStyles.Bottom,
            Margin = new Padding(10, 0, 0, 5)
        }, 1, 0);
        hero.Controls.Add(titleRow, 0, row++);

        hero.Controls.Add(new Label
        {
            Text = "Battlefield V 私有服务器启动器",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.SubtitleFont,
            Margin = new Padding(0, 2, 0, 8)
        }, 0, row++);

        hero.Controls.Add(new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 12) }, 0, row++);

        hero.Controls.Add(new Label
        {
            Text = "先启动游戏，再进入在线或局域网模式。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SubtitleFont,
            MaximumSize = new Size(640, 0),
            Margin = new Padding(0, 0, 0, 18)
        }, 0, row++);

        var launchActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8)
        };

        _startGameButton = new UiButton { Text = "启动游戏", Tag = "启动游戏" };
        UiTheme.StyleLargePrimaryButton(_startGameButton);
        _startGameButton.Margin = new Padding(0, 0, 12, 0);
        _startGameButton.Click += async (_, _) => await StartGameAsync();
        launchActions.Controls.Add(_startGameButton);

        _startSettingsButton = UiFactory.MakeSmallButton("设置与诊断");
        _startSettingsButton.Margin = new Padding(0, 0, 8, 0);
        _startSettingsButton.Click += (_, _) => ShowSettingsPage();
        launchActions.Controls.Add(_startSettingsButton);

        _cancelWaitButton = UiFactory.MakeSmallButton("取消等待");
        _cancelWaitButton.Visible = false;
        _cancelWaitButton.Margin = new Padding(0, 0, 8, 0);
        _cancelWaitButton.Click += (_, _) => CancelLaunchWait();
        launchActions.Controls.Add(_cancelWaitButton);
        UiTheme.CenterFlowChildren(launchActions);
        hero.Controls.Add(launchActions, 0, row++);

        var statusCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 6, 0, 14),
            CardColor = UiTheme.PanelSurface,
            BorderColor = UiTheme.CardBorder
        };
        var statusLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        statusLayout.Controls.Add(new Label
        {
            Text = "STATUS",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 2, 12, 0)
        }, 0, 0);
        _startStatusLabel = new Label
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.BodyFont,
            MaximumSize = new Size(610, 0),
            Text = "准备就绪。点击“启动游戏”。",
            Margin = new Padding(0, 0, 0, 0)
        };
        statusLayout.Controls.Add(_startStatusLabel, 1, 0);
        statusCard.Controls.Add(statusLayout);
        hero.Controls.Add(statusCard, 0, row++);

        hero.Controls.Add(new Panel { Height = 1, BackColor = Color.Transparent, Dock = DockStyle.Fill }, 0, row++);

        hero.Controls.Add(new Label
        {
            Text = "RCON // TCP   LAN // UDP 42618   RUNTIME // TONGA.DLL",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.TechFont,
            Margin = new Padding(0, 8, 0, 0)
        }, 0, row);

        heroCard.Controls.Add(hero);
        root.Controls.Add(heroCard, 1, 0);
        page.Controls.Add(root);
        return page;
    }

    private async Task StartGameAsync()
    {
        _startGameButton.Enabled = false;
        try
        {
            if (await EnsureRuntimeAsync())
                _log.Info("TONGA runtime is ready; feature pages unlocked.");
        }
        finally
        {
            if (!_closing && !IsDisposed)
            {
                _startGameButton.Enabled = true;
                UpdateStartPageState();
            }
        }
    }

    private void ReturnToMainMenu()
    {
        ShowFeaturePage(PageIds.MainMenu);
    }

    private void SetFeatureUi(bool show)
    {
        if (_tabs is null)
            return;
        if (InvokeRequired)
        {
            PostToUi(() => SetFeatureUi(show));
            return;
        }
        if (_featureUiShown == show)
            return;

        var featureViews = _pages.FeaturePages.Select(page => page.View).ToArray();

        if (show)
        {
            // Add the feature pages and select the main menu before removing
            // the start page. Removing the selected start page first makes the
            // tab control jump to Settings and briefly paints that page.
            _featureUiShown = true;
            _tabs.SuspendLayout();
            try
            {
                for (var i = 0; i < featureViews.Length; i++)
                {
                    var page = featureViews[i];
                    if (!_tabs.TabPages.Contains(page))
                        _tabs.TabPages.Insert(i, page);
                }

                _tabs.SelectedTab = _mainMenuTab;
                if (_tabs.TabPages.Contains(_startTab))
                    _tabs.TabPages.Remove(_startTab);
            }
            finally
            {
                _tabs.ResumeLayout(true);
            }

            _tabs.RefreshTabs();
            NotifyFeatureAccessChanged();
        }
        else
        {
            // Set the flag before removing pages so the selected-tab handler
            // cannot start LAN discovery while pages are being detached.
            _featureUiShown = false;
            _roomSession.Clear();
            _roomRoster.Clear();
            _runtimeSettings = null;
            NotifyFeatureAccessChanged();
            _tabs.SuspendLayout();
            try
            {
                if (!_tabs.TabPages.Contains(_startTab))
                    _tabs.TabPages.Insert(0, _startTab);
                _tabs.SelectedTab = _startTab;

                foreach (var page in featureViews)
                {
                    if (_tabs.TabPages.Contains(page))
                        _tabs.TabPages.Remove(page);
                }
            }
            finally
            {
                _tabs.ResumeLayout(true);
            }

            _tabs.RefreshTabs();
        }

        _featureUiShown = show;
        UpdateNavigationChrome();
        _attachFromSettingsButton.Enabled = show;
        _disconnectButton.Enabled = show;

        UpdateStatusLabels();
        UpdateStartPageState();
        // 解锁/锁定会同时改变页面集合、指令轨按钮和状态文本；一次整窗
        // 失效确保这些同步发生的布局变化不会留下遗漏的子窗口表面。
        Invalidate(true);
    }

    private void NotifyFeatureAccessChanged()
    {
        _pages.NotifyFeatureAccessChanged(_featureUiShown);
    }

    private async Task ReturnToStartAsync()
    {
        if (_closing)
            return;

        if (!_featureUiShown)
        {
            if (_tabs is not null && _tabs.TabPages.Contains(_startTab))
                _tabs.SelectedTab = _startTab;
            return;
        }

        if (_roomSession.Current is not null &&
            UiMessageBox.Show(this,
                Loc.T("返回启动页将关闭当前房间并结束房主控制。BFV 不会被关闭。继续？"),
                Loc.T("返回启动页"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        var rcon = _rcon;
        _rcon = null;
        if (rcon is not null)
        {
            try { await rcon.DisposeAsync(); } catch { }
        }

        RestoreEaac("Returned to start page", showError: true);
        SetFeatureUi(false);
        _log.Info("Returned to the TONGA start page.");
    }

    private void UpdateStartPageState()
    {
        if (_startStatusLabel is null)
            return;

        if (_cancelWaitButton?.Visible == true && !_startStatusFromState)
        {
            RefreshStartStatusText();
            return;
        }

        var running = BfvLocator.FindRunning();
        var pendingReusable = running is null &&
                              _pendingLaunch.TryBeginReuse(
                                  DateTime.UtcNow, PendingLaunchReuseWindow, out _);
        var controlListenerAvailable = running?.TongaModuleState == TongaModuleState.Loaded &&
                                       FindExistingControlPort(running.Pid) is not null;
        string status;
        Color color;

        if (_rcon?.IsAuthenticated == true)
        {
            status = "已连接 TONGA 运行时。";
            color = StartOkColor;
        }
        else if (running is null)
        {
            if (pendingReusable)
            {
                status = "已停止等待；Steam/EA 启动请求仍在进行，点击“继续等待”会继续等待，不会重复发起启动。";
                color = StartWarningColor;
            }
            else
            {
                status = "BFV 未运行。点击“启动游戏”开始。";
                color = UiTheme.TextPrimary;
            }
        }
        else if (running.TongaModuleState == TongaModuleState.Loaded)
        {
            if (controlListenerAvailable)
            {
                status = "BFV 已运行并加载 Tonga.dll；点击“启动游戏”将尝试连接。若 TONGA 已停止接受新连接，需要完全退出 BFV 后重新启动。";
                color = StartWarningColor;
            }
            else
            {
                status = "BFV 正在运行并加载了 Tonga.dll，但 TONGA 控制连接已关闭；请完全退出 BFV 后重新启动。";
                color = StartErrorColor;
            }
        }
        else if (running.TongaModuleState == TongaModuleState.Unknown)
        {
            status = BfvLocator.IsEaacActive()
                ? "BFV 未加载 Tonga.dll 且 EAAC 正在运行，请先退出 BFV。"
                : "无法读取 BFV 模块列表，请先退出 BFV。";
            color = StartErrorColor;
        }
        else
        {
            status = BfvLocator.IsEaacActive()
                ? "BFV 未加载 Tonga.dll 且 EAAC 正在运行，请先退出 BFV。"
                : "BFV 已运行，点击“启动游戏”尝试注入。";
            color = BfvLocator.IsEaacActive() ? StartErrorColor : UiTheme.TextPrimary;
        }

        UpdateStartGameButtonText(pendingReusable);
        SetStartPageStatusCore(status, color, true);
    }

    private void UpdateStartGameButtonText(bool pendingReusable)
    {
        if (_startGameButton is null || _startGameButton.IsDisposed)
            return;

        var source = pendingReusable ? "继续等待" : "启动游戏";
        _startGameButton.Tag = source;
        var text = Loc.T(source);
        if (!string.Equals(_startGameButton.Text, text, StringComparison.Ordinal))
            _startGameButton.Text = text;
    }

    private string? GetGamePathForEaac()
    {
        var path = BfvLocator.NormalizeGamePath(_gamePath);
        if (path is not null)
            return path;

        if (_bfvPathBox is not null)
        {
            path = BfvLocator.NormalizeGamePath(_bfvPathBox.Text);
            if (path is not null)
                return path;
        }

        return BfvLocator.NormalizeGamePath(_settings.BfvPath) ?? BfvLocator.FindInstalled();
    }

    private void RestoreEaac(string context, bool showError)
    {
        var gamePath = GetGamePathForEaac();
        if (gamePath is null)
            return;

        var result = EaacBypass.Restore(gamePath);
        if (result.Outcome is EaacBypassOutcome.Restored or EaacBypassOutcome.AlreadyRestored or EaacBypassOutcome.NotInstalled)
        {
            if (result.Outcome == EaacBypassOutcome.Restored)
                _log.Info(result.Message + " (" + context + ")");
            return;
        }

        _log.Error("EAAC restore failed: " + result.Message + " (" + context + ")");
        if (showError)
        {
            UiMessageBox.Show(this,
                Loc.T("恢复游戏文件失败。\n\n请检查游戏目录是否可写，或关闭占用文件的程序后重试。"),
                Loc.T("恢复失败"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
