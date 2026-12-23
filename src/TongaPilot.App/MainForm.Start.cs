using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading;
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

        var helpButton = UiFactory.MakeSmallButton("帮助");
        helpButton.Margin = new Padding(0, 0, 8, 0);
        helpButton.Click += (_, _) => ShowFeaturePage(PageIds.Help);
        launchActions.Controls.Add(helpButton);

        _updateBotsButton = UiFactory.MakeSmallButton("安装或更新人机插件");
        _updateBotsButton.Margin = new Padding(0, 0, 8, 0);
        _updateBotsButton.Click += async (_, _) => await UpdateBundledBotsAsync();
        launchActions.Controls.Add(_updateBotsButton);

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

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footer.Controls.Add(new Label
        {
            Text = "RCON // TCP   LAN // UDP 42618   RUNTIME // TONGA.DLL",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.TechFont,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        }, 0, 0);
        var githubLink = new GitHubLink { Anchor = AnchorStyles.Right, Margin = new Padding(8, 0, 0, 0) };
        githubLink.RepositoryClicked += (_, _) => OpenGitHubRepository();
        footer.Controls.Add(githubLink, 1, 0);
        hero.Controls.Add(footer, 0, row);

        heroCard.Controls.Add(hero);
        root.Controls.Add(heroCard, 1, 0);
        page.Controls.Add(root);
        return page;
    }

    private async Task UpdateBundledBotsAsync()
    {
        if (_updateBotsButton is null || _botSourceUpdateRunning ||
            _startGameButton is { Enabled: false })
            return;

        if (BfvLocator.FindAllRunning().Count > 0)
        {
            UiMessageBox.Show(this,
                Loc.T("请先完全退出 Battlefield V，再更新 Bot 插件。更新会写入游戏目录，当前运行的游戏不会重新加载插件。"),
                Loc.T("安装或更新人机插件"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var instance = ResolveBotInstanceDirectory();
        if (instance is null)
        {
            using var folder = new FolderBrowserDialog
            {
                Description = Loc.T("未能自动定位 BFV 游戏目录。请选择游戏根目录或服务器实例目录。"),
                UseDescriptionForTitle = true
            };
            if (folder.ShowDialog(this) != DialogResult.OK)
                return;
            instance = folder.SelectedPath.Trim();
        }

        BotPluginTargetInspection inspection;
        try
        {
            inspection = BotPluginInstaller.InspectTarget(instance);
        }
        catch (Exception ex)
        {
            _log.Warn("Bot target preflight failed: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.F("无法使用所选游戏目录进行安全检测。{0}\n\n请确认目录正确、plugins/modlist.txt 未损坏且没有被其他程序占用。", ex.Message),
                Loc.T("安装或更新人机插件"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var pluginsState = inspection.PluginsDirectoryExists
            ? Loc.T("已检测到") : Loc.T("不存在，将自动创建");
        var modlistState = !inspection.ModListExists
            ? Loc.T("不存在，将自动创建并登记")
            : inspection.BotEnabled
                ? Loc.T("文件有效，已登记 Tonga-Bots")
                : Loc.T("文件有效，安装时将追加 Tonga-Bots 条目");
        var pluginState = !inspection.PluginDirectoryExists
            ? Loc.T("尚未安装，将部署集成版本")
            : !inspection.PluginStructureValid
                ? Loc.T("目录不完整，将修复并部署集成版本")
                : inspection.LauncherBridgePresent
                    ? Loc.T("已检测到有效插件和启动器桥接，将更新")
                    : Loc.T("已检测到旧版插件，将更新并加入启动器桥接");
        var prompt = Loc.F(
            "目标游戏目录：{0}\nplugins：{1}\nmodlist.txt：{2}\nTonga-Bots：{3}\n\n继续从 MarneBF/Tonga-Bots main 获取最新源码，合入 !bots behavior 指令与启动器滑块桥接并部署吗？现有 Shared/Config.lua、插件 data 数据和 modlist 中的其他条目会保留，被替换的插件文件会备份。安装后需要重新创建房主对局以加载更新。",
            inspection.InstanceDirectory, pluginsState, modlistState, pluginState);
        var legacyBridge = inspection.LauncherBridgePresent && !inspection.SupportsCountRemoval;
        var choice = legacyBridge
            ? BotManagementDialogs.ShowUpgrade(this, inspection.InstanceDirectory)
            : UiMessageBox.Show(this, prompt, Loc.T("安装或更新人机插件"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        var useBundled = legacyBridge && choice == DialogResult.No;
        if (!useBundled && choice != DialogResult.Yes)
            return;

        _botSourceUpdateRunning = true;
        _updateBotsButton.Enabled = false;
        if (_startGameButton is { IsDisposed: false })
            _startGameButton.Enabled = false;
        SetStartPageStatus(useBundled ? "正在校验并安装随附人机插件…" : "正在从 MarneBF/Tonga-Bots 获取并安装最新人机插件…", UiTheme.TextMuted);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var upstreamReady = false;
        try
        {
            var bundled = Path.Combine(_paths.BaseDirectory, "bots", "Tonga-Bots");
            var source = "local bundle";
            if (!useBundled)
            {
                var result = await new BotPluginUpdater().UpdateBundledAsync(bundled, cancellation.Token);
                upstreamReady = true;
                source = $"snapshot {result.Snapshot} from {result.Source}";
                if (result.Changed)
                {
                    _log.Info($"Bundled Tonga-Bots updated from {result.Source} main archive snapshot {result.Snapshot}. Files changed: {result.UpdatedFiles}.");
                    SetStartPageStatus("已合并上游源码快照 {0}（{1}），正在安装启动器桥接版本…", UiTheme.TextMuted,
                        result.Snapshot[..12], result.Source);
                }
                else SetStartPageStatus("上游源码已是最新（{0}），正在安装启动器桥接版本…", UiTheme.TextMuted, result.Source);
            }
            if (BfvLocator.FindAllRunning().Count > 0)
            {
                SetStartPageStatus("请先完全退出 Battlefield V，再更新 Bot 插件。更新会写入游戏目录，当前运行的游戏不会重新加载插件。", StartWarningColor);
                return;
            }

            var installed = await Task.Run(() => BotPluginInstaller.Install(bundled, instance), cancellation.Token);
            _settings.BotServerInstancePath = instance;
            _settings.Save(_paths.LauncherSettingsPath);
            _log.Info($"Tonga-Bots {source} installed to {installed.PluginDirectory}. Counted removal verified. Backup created: {installed.BackupDirectory ?? "none"}. Existing Config.lua and plugin data were preserved.");
            SetStartPageStatus("人机插件已安装或更新。检测和完整性校验通过，配置与数据已保留，请重新创建房主对局", StartOkColor);
        }
        catch (OperationCanceledException ex) when (!cancellation.IsCancellationRequested)
        {
            _log.Error("Bot upstream update request timed out or was interrupted: " + ex.Message);
            SetStartPageStatus("连接上游超时或被网络中断，当前随附版本保持不变。请重试", StartErrorColor);
        }
        catch (OperationCanceledException)
        {
            SetStartPageStatus("Tonga-Bots 更新已取消，当前随附版本保持不变", StartWarningColor);
        }
        catch (BotPluginMergeConflictException ex)
        {
            _log.Error("Bot upstream merge conflict: " + ex.RelativePath);
            SetStartPageStatus("上游修改与启动器集成在 {0} 中冲突，当前版本未替换", StartWarningColor, ex.RelativePath);
        }
        catch (Exception ex) when (useBundled)
        {
            _log.Error("Bundled Bot plugin installation failed: " + ex.Message);
            SetStartPageStatus("随附版安装失败，请检查启动器文件是否完整及游戏目录写入权限，详情见日志", StartErrorColor);
        }
        catch (Exception ex)
        {
            _log.Error("Bot upstream update failed: " + ex.Message);
            SetStartPageStatus(upstreamReady
                ? "上游源码已就绪，但人机插件安装失败。现有配置和数据保持不变，请检查目录权限"
                : "无法获取/校验上游源码或写入启动器随附文件，现有版本保持不变。请检查网络和启动器目录权限后重试", StartErrorColor);
        }
        finally
        {
            _botSourceUpdateRunning = false;
            if (!IsDisposed && _updateBotsButton is { IsDisposed: false })
                _updateBotsButton.Enabled = true;
            if (!IsDisposed && _startGameButton is { IsDisposed: false })
                _startGameButton.Enabled = true;
        }
    }

    private string? ResolveBotInstanceDirectory()
    {
        var configured = _settings.BotServerInstancePath?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return Path.GetFullPath(configured);

        var gamePath = BfvLocator.NormalizeGamePath(_gamePath) ??
                       BfvLocator.NormalizeGamePath(_settings.BfvPath) ?? BfvLocator.FindInstalled();
        return gamePath is null ? null : Path.GetDirectoryName(gamePath);
    }

    private async Task StartGameAsync()
    {
        if (_botSourceUpdateRunning)
            return;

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

    private void OpenGitHubRepository()
    {
        try
        {
            Process.Start(new ProcessStartInfo(GitHubLink.RepositoryUrl) { UseShellExecute = true });
            _log.Info("Opened the project GitHub repository.");
        }
        catch (Exception ex)
        {
            _log.Warn("Could not open the project GitHub repository: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("无法打开 GitHub 仓库。请检查默认浏览器设置。"),
                Loc.T("GitHub 仓库"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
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
