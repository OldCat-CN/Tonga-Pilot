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

    private enum BotPluginCheckState
    {
        NotChecked,
        Checking,
        Succeeded,
        Failed
    }

    private BotPluginStatusCard _botPluginCard = null!;
    private StartPageCanvas _startPageCanvas = null!;
    private BotPluginCheckState _botPluginCheckState;
    private BotPluginTargetInspection? _botPluginInspection;
    private BotPluginUpdateCheck? _botPluginLatestCheck;
    private CancellationTokenSource? _botPluginCheckCts;
    private int _botPluginCheckVersion;
    private int _botPluginOperationVersion;
    private bool _botPluginTargetMissing;
    private bool _botPluginInspectFailed;
    private string? _botPluginSuccessSource;
    private bool _botPluginAcceptProgress;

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
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(18, 12, 18, 14)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heroCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 6, 0),
            Padding = new Padding(30, 26, 30, 24),
            CardColor = Color.FromArgb(178, 2, 9, 16),
            BorderColor = UiTheme.CardBorder
        };

        var hero = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 10,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 9; i++)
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
            MaximumSize = new Size(520, 0),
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

        _startGameButton = new HudSplitButton { Text = "启动游戏", Tag = "启动游戏" };
        _startGameButton.Margin = new Padding(0, 0, 12, 0);
        _startGameButton.Click += async (_, _) => await StartGameAsync();
        _startGameButton.DropDownRequested += (_, _) => ShowLaunchMethodMenu();
        launchActions.Controls.Add(_startGameButton);

        _startSettingsButton = UiFactory.MakeSmallButton("设置与诊断");
        _startSettingsButton.Margin = new Padding(0, 0, 8, 0);
        _startSettingsButton.Click += (_, _) => ShowSettingsPage();
        launchActions.Controls.Add(_startSettingsButton);

        _updateBotsButton = UiFactory.MakeSmallButton("安装人机插件");
        _updateBotsButton.Tag = "安装人机插件";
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
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
            MaximumSize = new Size(520, 0),
            Text = "准备就绪。点击“启动游戏”。",
            Margin = new Padding(0, 0, 0, 0)
        };
        statusLayout.Controls.Add(_startStatusLabel, 1, 0);

        _startupCleanupSection = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0),
            Visible = false
        };
        _startupCleanupSection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _startupCleanupSection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _startupCleanupSection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _startupCleanupSection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var cleanupDivider = new HudDivider
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 6)
        };
        _startupCleanupSection.Controls.Add(cleanupDivider, 0, 0);
        _startupCleanupSection.SetColumnSpan(cleanupDivider, 2);
        _startupCleanupSection.Controls.Add(new Label
        {
            Text = "多次启动失败时可尝试清理；会结束 BFV / EA 后台进程。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.BodyFont,
            MaximumSize = new Size(460, 0),
            Margin = new Padding(0, 5, 12, 0),
            UseMnemonic = false
        }, 0, 1);
        _cleanupProcessesButton = UiFactory.MakeSmallButton("清理后台进程");
        _cleanupProcessesButton.Tag = "清理后台进程";
        UiTheme.StyleStandardButton(_cleanupProcessesButton, danger: true);
        _cleanupProcessesButton.Margin = new Padding(8, 0, 0, 0);
        _cleanupProcessesButton.Click += async (_, _) => await CleanupBackgroundProcessesAsync();
        _startupCleanupSection.Controls.Add(_cleanupProcessesButton, 1, 1);
        statusLayout.Controls.Add(_startupCleanupSection, 0, 1);
        statusLayout.SetColumnSpan(_startupCleanupSection, 2);

        statusCard.Controls.Add(statusLayout);
        hero.Controls.Add(statusCard, 0, row++);

        _botPluginCard = new BotPluginStatusCard();
        _botPluginCard.CheckRequested += async (_, _) => await OnBotPluginCardActionAsync();
        _botPluginCard.UninstallRequested += async (_, _) => await UninstallBotPluginAsync();
        hero.Controls.Add(_botPluginCard, 0, row++);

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
        root.Controls.Add(heroCard, 0, 0);

        _launcherUpdateCard = new LauncherUpdateCard
        {
            Margin = new Padding(6, 0, 0, 0)
        };
        InitializeLauncherUpdateCard();
        root.Controls.Add(_launcherUpdateCard, 1, 0);

        // The visible start page is one custom-painted control. The original
        // layout tree remains only as a hidden state holder so existing shell
        // code can keep updating button/card properties; the multiline notes
        // editor is moved into the canvas as the controlled native overlay.
        page.AutoScroll = false;
        root.Visible = false;
        var canvas = new StartPageCanvas(
            _startGameButton,
            _startSettingsButton,
            _updateBotsButton,
            _cancelWaitButton,
            _startStatusLabel,
            _startupCleanupSection,
            _cleanupProcessesButton,
            _botPluginCard,
            _launcherUpdateCard,
            _launcherUpdateCard.NotesBox,
            root)
        {
            Dock = DockStyle.Fill
        };
        page.Controls.Add(canvas);
        canvas.BringToFront();
        _startPageCanvas = canvas;
        return page;
    }

    private async Task OnBotPluginCardActionAsync()
    {
        if (_botPluginOperationRunning)
            return;
        if (GetBotPluginCardAction() != BotPluginCardAction.Check)
        {
            await UpdateBundledBotsAsync(onlineOnly: true);
            return;
        }
        await CheckBotPluginUpdatesAsync(manual: true);
    }

    private async Task UpdateBundledBotsAsync(bool onlineOnly = false)
    {
        if (_updateBotsButton is null || _botPluginOperationRunning)
            return;
        var oneClickCaption = GetBotPluginCardAction() == BotPluginCardAction.Install
            ? "一键安装"
            : "一键更新";
        if (_startGameButton is { Enabled: false })
        {
            var caption = onlineOnly ? oneClickCaption : _updateBotsButton.Tag as string ?? "更新人机插件";
            UiMessageBox.Show(this,
                Loc.T("正在启动或连接游戏，请等待当前流程完成后再安装或更新人机插件。"),
                Loc.T(caption), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        CancelBotPluginCheck();
        if (_botPluginCheckState == BotPluginCheckState.Checking)
            _botPluginCheckState = _botPluginLatestCheck is null
                ? BotPluginCheckState.NotChecked
                : BotPluginCheckState.Succeeded;
        UpdateBotPluginSummaryStatus();
        if (BfvLocator.FindAllRunning().Count > 0)
        {
            UiMessageBox.Show(this,
                Loc.T("请先完全退出 Battlefield V，再更新人机插件。"),
                Loc.T(onlineOnly ? oneClickCaption : "更新人机插件"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var instance = ResolveBotInstanceDirectory();
        if (instance is null)
        {
            using var folder = new FolderBrowserDialog
            {
                Description = Loc.T("选择 BFV 游戏根目录或服务器实例目录。"),
                UseDescriptionForTitle = true
            };
            if (folder.ShowDialog(this) != DialogResult.OK)
                return;
            instance = folder.SelectedPath.Trim();
        }

        BotPluginTargetInspection inspection;
        try
        {
            inspection = InspectBotPluginTarget(instance);
        }
        catch (Exception ex)
        {
            _log.Warn("Bot target preflight failed: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("无法使用所选游戏目录，请检查目录和插件文件是否完整。"),
                Loc.T(onlineOnly ? oneClickCaption : "安装人机插件"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshBotPluginLocalState();
            return;
        }

        var useBundled = false;
        if (!onlineOnly)
        {
            var legacyBridge = inspection.LauncherBridgePresent && !inspection.SupportsCountRemoval;
            var choice = BotManagementDialogs.ShowInstall(
                this, inspection.InstanceDirectory, inspection.IsInstalled, legacyBridge);
            useBundled = choice == DialogResult.No;
            if (!useBundled && choice != DialogResult.Yes)
                return;
        }
        var previousCheck = useBundled ? null : GetReusableBotPluginUpdateCheck();

        _botPluginOperationRunning = true;
        var operation = ++_botPluginOperationVersion;
        _botPluginAcceptProgress = false;
        _botPluginSuccessSource = null;
        _updateBotsButton.Enabled = false;
        if (_startGameButton is { IsDisposed: false })
            _startGameButton.Enabled = false;
        _botPluginCard.SetOperationBusy(true);
        _botPluginCard.SetCheckBusy(false);
        if (useBundled)
        {
            _botPluginCard.SetStatus("正在安装人机插件…", UiTheme.TextMuted);
        }
        else if (previousCheck is null)
        {
            _botPluginCard.SetStatus("正在检查更新…", UiTheme.TextMuted);
        }
        else
        {
            var source = string.IsNullOrWhiteSpace(previousCheck.Source) ? "—" : previousCheck.Source!;
            _botPluginCard.SetStatus("正在从 {0} 下载…", UiTheme.TextPrimary, source);
        }
        _botPluginCard.SetDetail(null);
        _botPluginCard.SetProgress(null, false);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var upstreamReady = false;
        var installing = false;
        try
        {
            var bundled = Path.Combine(_paths.BaseDirectory, "bots", "Tonga-Bots");
            var repository = BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl);
            BotPluginInstallIdentity identity;
            if (!useBundled)
            {
                _botPluginAcceptProgress = true;
                var progress = new Progress<BotPluginUpdateProgress>(value =>
                    ApplyBotPluginProgress(operation, value));
                var result = await new BotPluginUpdater(
                    productVersion: LauncherVersion.Number,
                    repositoryUrl: repository.Url).UpdateBundledAsync(
                    bundled, progress, cancellation.Token, previousCheck);
                _botPluginAcceptProgress = false;
                upstreamReady = true;
                identity = new(result.Commit, result.Snapshot, result.Source,
                    LauncherVersion.Number, DateTimeOffset.UtcNow);
                _botPluginLatestCheck = new(result.Commit, result.Source, repository.Url);
                _botPluginCheckState = BotPluginCheckState.Succeeded;
                _botPluginCard.SetLatest(result.Commit);
                _log.Info($"Bundled Tonga-Bots updated from {result.Source} archive " +
                    $"({repository.Url}, {result.Commit}), snapshot {result.Snapshot}. " +
                    $"Files changed: {result.UpdatedFiles}.");
            }
            else
            {
                _botPluginAcceptProgress = true;
                var progress = new Progress<BotPluginUpdateProgress>(value =>
                    ApplyBotPluginProgress(operation, value));
                var result = await new BotPluginUpdater().PrepareBundledAsync(
                    bundled, progress, cancellation.Token);
                _botPluginAcceptProgress = false;
                upstreamReady = true;
                identity = new(result.Commit, result.Snapshot, result.Source,
                    LauncherVersion.Number, DateTimeOffset.UtcNow);
            }

            if (BfvLocator.FindAllRunning().Count > 0)
            {
                _botPluginCard.SetStatus("请先完全退出 Battlefield V", UiTheme.Warning);
                _botPluginCard.SetProgress(null, false);
                _botPluginCard.SetDetail(null);
                return;
            }

            _botPluginCard.SetProgress(100, true);
            _botPluginCard.SetStatus("正在安装人机插件…", UiTheme.TextMuted);
            _botPluginCard.SetDetail(null);
            installing = true;
            var installed = await Task.Run(
                () => BotPluginInstaller.Install(bundled, instance, identity), cancellation.Token);
            PrepareBotBehaviorSession(instance);
            _settings.BotServerInstancePath = instance;
            _settings.Save(_paths.LauncherSettingsPath);
            _log.Info($"Tonga-Bots installed to {installed.PluginDirectory}. Identity: " +
                $"{identity.UpstreamCommit ?? "unknown"} from {identity.Source ?? "unknown"}. " +
                $"Backup created: {installed.BackupDirectory ?? "none"}. Existing Config.lua and plugin data were preserved.");

            BotPluginTargetInspection? refreshed = null;
            try
            {
                refreshed = InspectBotPluginTarget(instance);
            }
            catch (Exception ex)
            {
                _log.Warn("Bot plugin installed but its final inspection failed: " + ex.Message);
            }
            _botPluginInspection = refreshed;
            _botPluginTargetMissing = false;
            _botPluginInspectFailed = refreshed is null;
            _botPluginCard.SetUninstallAvailable(
                refreshed is null || refreshed.PluginDirectoryExists || refreshed.BotEnabled);
            UpdateBotPluginLocalCard();
            _botPluginCard.SetProgress(null, false);
            _botPluginCard.SetDetail(null);
            UpdateBotPluginActionLabel(refreshed is null || refreshed.IsInstalled);
            _botPluginSuccessSource = inspection.IsInstalled
                ? "更新完成"
                : "安装完成";
            _botPluginCard.SetStatus(_botPluginSuccessSource, StartOkColor);
        }
        catch (OperationCanceledException ex) when (!cancellation.IsCancellationRequested)
        {
            _log.Error("Bot plugin update request timed out or was interrupted: " + ex.Message);
            _botPluginCard.SetStatus("更新超时，请重试", StartErrorColor);
        }
        catch (OperationCanceledException)
        {
            if (!_closing && !IsDisposed)
                _botPluginCard.SetStatus("更新已取消", StartWarningColor);
        }
        catch (BotPluginAdaptationException ex)
        {
            _log.Error("Bot upstream adaptation failed: " + ex.RelativePath);
            _botPluginCard.SetStatus("上游适配不兼容，当前插件未替换", StartWarningColor);
        }
        catch (Exception ex) when (installing)
        {
            _log.Error("Bot plugin installation failed: " + ex.Message);
            _botPluginCard.SetStatus("安装失败，请检查游戏目录", StartErrorColor);
        }
        catch (Exception ex)
        {
            _log.Error("Bot plugin update failed (" +
                (useBundled ? "bundled" : "online") + "): " + ex.Message);
            _botPluginCard.SetStatus(upstreamReady
                ? "下载完成，但未能写入启动器文件，请重试"
                : useBundled ? "安装失败，请检查启动器文件" : "更新失败，请检查网络和启动器文件", StartErrorColor);
        }
        finally
        {
            _botPluginAcceptProgress = false;
            _botPluginOperationVersion++;
            _botPluginOperationRunning = false;
            if (!IsDisposed && _updateBotsButton is { IsDisposed: false })
                _updateBotsButton.Enabled = true;
            if (!IsDisposed && _startGameButton is { IsDisposed: false })
                _startGameButton.Enabled = true;
            if (!IsDisposed && _botPluginCard is { IsDisposed: false })
            {
                _botPluginCard.SetOperationBusy(false);
                _botPluginCard.SetCheckBusy(false);
                _botPluginCard.StopProgress();
                _botPluginCard.SetDetail(null);
            }
        }
    }

    private async Task UninstallBotPluginAsync()
    {
        if (_botPluginOperationRunning || _botPluginCheckState == BotPluginCheckState.Checking)
            return;
        if (BfvLocator.FindAllRunning().Count > 0)
        {
            UiMessageBox.Show(this,
                Loc.T("请先完全退出 Battlefield V，再卸载人机插件。"),
                Loc.T("卸载人机插件"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var instance = ResolveBotInstanceDirectory();
        if (instance is null)
        {
            _botPluginCard.SetStatus("未检测到游戏目录", UiTheme.Warning);
            return;
        }

        BotPluginTargetInspection inspection;
        try
        {
            inspection = InspectBotPluginTarget(instance);
        }
        catch (Exception ex)
        {
            _log.Warn("Bot uninstall preflight failed: " + ex.Message);
            _botPluginCard.SetStatus("卸载失败，请检查游戏目录", StartErrorColor);
            return;
        }

        if (!inspection.PluginDirectoryExists && !inspection.BotEnabled)
        {
            RefreshBotPluginLocalState();
            return;
        }
        if (UiMessageBox.Show(this, Loc.F(
                    "目标游戏目录：{0}\n将备份并移除人机插件，并移除 modlist 登记。继续吗？",
                    inspection.InstanceDirectory),
                Loc.T("卸载人机插件"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        _botPluginOperationRunning = true;
        _botPluginSuccessSource = null;
        _updateBotsButton.Enabled = false;
        if (_startGameButton is { IsDisposed: false })
            _startGameButton.Enabled = false;
        _botPluginCard.SetOperationBusy(true);
        _botPluginCard.SetCheckBusy(false);
        _botPluginCard.SetStatus("正在卸载人机插件…", UiTheme.TextMuted);
        _botPluginCard.SetDetail(null);
        _botPluginCard.StopProgress();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try
        {
            var result = await Task.Run(
                () => BotPluginInstaller.Uninstall(instance), cancellation.Token);
            _log.Info($"Tonga-Bots uninstalled from {instance}. " +
                $"Backup: {result.BackupDirectory ?? "none"}. Modlist changed: {result.ModListChanged}.");
            _botPluginOperationRunning = false;
            if (_closing || IsDisposed)
                return;
            _botPluginInspection = null;
            _botPluginTargetMissing = false;
            _botPluginInspectFailed = false;
            _botPluginCard.SetUninstallAvailable(false);
            UpdateBotPluginActionLabel(false);
            _botPluginCard.SetLocalState(BotPluginLocalState.NotInstalled);
            RefreshBotPluginCardAction();
            _botPluginSuccessSource = "已卸载";
            UpdateBotPluginSummaryStatus();
            try
            {
                RefreshBotPluginLocalState(preserveSuccess: true);
            }
            catch (Exception refreshError)
            {
                _log.Warn("Bot plugin was removed but its post-uninstall refresh failed: " +
                    refreshError.Message);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closing && !IsDisposed)
                _botPluginCard.SetStatus("卸载已取消", StartWarningColor);
        }
        catch (Exception ex)
        {
            _log.Error("Bot plugin uninstall failed: " + ex.Message);
            if (!_closing && !IsDisposed)
                _botPluginCard.SetStatus("卸载失败，请检查游戏目录", StartErrorColor);
        }
        finally
        {
            _botPluginOperationRunning = false;
            if (!IsDisposed && _updateBotsButton is { IsDisposed: false })
                _updateBotsButton.Enabled = true;
            if (!IsDisposed && _startGameButton is { IsDisposed: false })
                _startGameButton.Enabled = true;
            if (!IsDisposed && _botPluginCard is { IsDisposed: false })
            {
                _botPluginCard.SetOperationBusy(false);
                _botPluginCard.SetCheckBusy(false);
            }
        }
    }

    private void ApplyBotPluginProgress(int operation, BotPluginUpdateProgress progress)
    {
        PostToUi(() =>
        {
            if (operation != _botPluginOperationVersion || !_botPluginAcceptProgress)
                return;
            var source = string.IsNullOrWhiteSpace(progress.Source) ? "—" : progress.Source!;
            switch (progress.Stage)
            {
                case BotPluginUpdateStage.Downloading:
                    var percent = progress.TotalBytes is > 0
                        ? (int?)Math.Clamp((int)Math.Round(progress.BytesReceived * 100d /
                            progress.TotalBytes.Value), 0, 100)
                        : null;
                    _botPluginCard.SetStatus("正在从 {0} 下载…", UiTheme.TextPrimary, source);
                    _botPluginCard.SetDetail(BotPluginStatusCard.FormatDownloadDetail(
                        progress.BytesReceived, progress.TotalBytes));
                    _botPluginCard.SetProgress(percent, true);
                    break;
                case BotPluginUpdateStage.Verifying:
                    _botPluginCard.SetProgress(100, true);
                    _botPluginCard.SetDetail(null);
                    _botPluginCard.SetStatus("正在校验更新包…", UiTheme.TextMuted);
                    break;
                case BotPluginUpdateStage.Adapting:
                    _botPluginCard.SetProgress(100, true);
                    _botPluginCard.SetDetail(null);
                    _botPluginCard.SetStatus("正在生成适配插件…", UiTheme.TextMuted);
                    break;
            }
        });
    }

    private async Task CheckBotPluginUpdatesAsync(bool manual)
    {
        if (_closing || _botPluginOperationRunning || _botPluginCard is null)
            return;
        if (!manual && _botPluginCheckState == BotPluginCheckState.Checking)
            return;
        if (manual && _botPluginCheckState == BotPluginCheckState.Checking)
            return;

        CancelBotPluginCheck();
        if (manual)
            _botPluginSuccessSource = null;
        var version = ++_botPluginCheckVersion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _botPluginCheckCts = cancellation;
        _botPluginCheckState = BotPluginCheckState.Checking;
        if (_botPluginCard is { IsDisposed: false })
        {
            _botPluginCard.SetCheckBusy(true);
            _botPluginCard.SetDetail(null);
            _botPluginCard.SetStatus("正在检查更新…", UiTheme.TextMuted);
        }

        try
        {
            var repository = BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl);
            var result = await new BotPluginUpdater(
                productVersion: LauncherVersion.Number,
                repositoryUrl: repository.Url).CheckForUpdateAsync(cancellation.Token);
            if (version != _botPluginCheckVersion || _closing || IsDisposed)
                return;
            _botPluginLatestCheck = result;
            _botPluginCheckState = BotPluginCheckState.Succeeded;
            _botPluginCard.SetLatest(result.Commit);
            _log.Info($"Bot plugin update check: main {result.Commit[..8]} from {result.Source} ({repository.Url}).");
            UpdateBotPluginSummaryStatus();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (version != _botPluginCheckVersion || _closing || IsDisposed)
                return;
            _botPluginCheckState = BotPluginCheckState.Failed;
            _log.Warn("Bot plugin update check failed: " + ex.Message);
            _botPluginCard.SetDetail(null);
            if (!UpdateBotPluginSummaryStatus())
                _botPluginCard.SetStatus("检查失败", UiTheme.Warning);
        }
        finally
        {
            if (version == _botPluginCheckVersion && !IsDisposed)
            {
                if (ReferenceEquals(_botPluginCheckCts, cancellation))
                    _botPluginCheckCts = null;
                _botPluginCard.SetCheckBusy(false);
            }
            cancellation.Dispose();
        }
    }

    private void CancelBotPluginCheck()
    {
        _botPluginCheckVersion++;
        var check = _botPluginCheckCts;
        _botPluginCheckCts = null;
        try { check?.Cancel(); } catch { }
        if (_botPluginCard is { IsDisposed: false })
            _botPluginCard.SetCheckBusy(false);
    }

    private void RefreshBotPluginLocalState(bool preserveSuccess = false)
    {
        if (IsDisposed || _botPluginCard is { IsDisposed: true })
            return;
        if (_botPluginOperationRunning)
            return;
        if (!preserveSuccess)
            _botPluginSuccessSource = null;
        var version = ++_botPluginLocalInspectVersion;
        _ = RefreshBotPluginLocalStateAsync(version);
    }

    private async Task RefreshBotPluginLocalStateAsync(int version)
    {
        var state = await Task.Run(InspectBotPluginLocalState);
        if (version != _botPluginLocalInspectVersion || _closing || IsDisposed ||
            _botPluginOperationRunning)
        {
            return;
        }
        if (_botPluginCard is null || _botPluginCard.IsDisposed)
            return;

        _botPluginTargetMissing = state.Instance is null;
        _botPluginInspectFailed = state.Failed;
        if (state.Failed)
            _log.Warn("Bot plugin local inspection failed: " + state.Error);

        _botPluginInspection = state.Inspection;
        if (state.Inspection is null)
        {
            _botPluginCard.SetUninstallAvailable(false);
            UpdateBotPluginActionLabel(false);
        }
        else
        {
            _botPluginCard.SetUninstallAvailable(
                state.Inspection.PluginDirectoryExists || state.Inspection.BotEnabled);
            UpdateBotPluginActionLabel(state.Inspection.IsInstalled);
        }
        UpdateBotPluginLocalCard();
        UpdateBotPluginSummaryStatus();
    }

    private (string? Instance, BotPluginTargetInspection? Inspection, bool Failed, string? Error)
        InspectBotPluginLocalState()
    {
        var instance = ResolveBotInstanceDirectory();
        if (instance is null)
            return (null, null, false, null);
        try
        {
            PrepareBotBehaviorSession(instance);
            return (instance, InspectBotPluginTarget(instance), false, null);
        }
        catch (Exception ex)
        {
            return (instance, null, true, ex.Message);
        }
    }

    private BotPluginTargetInspection InspectBotPluginTarget(string instance)
    {
        var inspection = BotPluginInstaller.InspectTarget(instance);
        if (!inspection.IsInstalled || !string.IsNullOrWhiteSpace(inspection.InstallIdentity?.UpstreamCommit))
            return inspection;

        var bundled = Path.Combine(_paths.BaseDirectory, "bots", "Tonga-Bots");
        var identity = BotPluginUpdater.ReadBundledIdentity(bundled, LauncherVersion.Number);
        if (identity?.UpstreamCommit is null ||
            !BotPluginInstaller.InstalledSourceMatchesBundle(instance, bundled))
            return inspection;

        _log.Info("Installed Tonga-Bots source matches the bundled plugin; using bundled commit " +
            identity.UpstreamCommit + " for display.");
        return inspection with { InstallIdentity = identity };
    }

    private void OnBotPluginRepositoryChanged()
    {
        if (_botPluginOperationRunning)
            return;
        CancelBotPluginCheck();
        _botPluginLatestCheck = null;
        _botPluginCheckState = BotPluginCheckState.NotChecked;
        _botPluginSuccessSource = null;
        if (_botPluginCard is { IsDisposed: false })
            _botPluginCard.SetLatest(null);
        RefreshBotPluginLocalState();
        _log.Info("Bot plugin repository changed to " +
            BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl).Url + ".");
        if (!_closing)
            _ = CheckBotPluginUpdatesAsync(manual: true);
    }

    private void UpdateBotPluginActionLabel(bool installed)
    {
        if (_updateBotsButton is null || _updateBotsButton.IsDisposed)
            return;
        var source = installed ? "更新人机插件" : "安装人机插件";
        _updateBotsButton.Tag = source;
        var text = Loc.T(source);
        if (!string.Equals(_updateBotsButton.Text, text, StringComparison.Ordinal))
            _updateBotsButton.Text = text;
    }

    private bool UpdateBotPluginSummaryStatus()
    {
        if (_botPluginCard is null || _botPluginCard.IsDisposed)
            return false;
        RefreshBotPluginCardAction();
        if (_botPluginSuccessSource is not null)
        {
            _botPluginCard.SetStatus(_botPluginSuccessSource, StartOkColor);
            return true;
        }
        if (_botPluginCheckState == BotPluginCheckState.Failed)
        {
            _botPluginCard.SetStatus("检查失败", UiTheme.Warning);
            return true;
        }
        if (_botPluginCheckState == BotPluginCheckState.Checking)
        {
            _botPluginCard.SetStatus("正在检查更新…", UiTheme.TextMuted);
            return true;
        }

        if (_botPluginInspectFailed)
        {
            _botPluginCard.SetStatus("无法检测插件", UiTheme.Warning);
            return true;
        }
        if (_botPluginTargetMissing)
        {
            _botPluginCard.SetStatus("未检测到游戏目录", UiTheme.Warning);
            return true;
        }
        var inspection = _botPluginInspection;
        if (inspection is null)
        {
            _botPluginCard.SetStatus("正在检测插件…", UiTheme.TextMuted);
            return true;
        }
        if (!inspection.IsInstalled)
        {
            var needsRepair = inspection.PluginDirectoryExists || inspection.BotEnabled;
            _botPluginCard.SetStatus(needsRepair ? "插件需要修复" : "未安装",
                needsRepair ? UiTheme.Warning : UiTheme.TextMuted);
            return true;
        }

        var latest = _botPluginLatestCheck;
        if (_botPluginCheckState != BotPluginCheckState.Succeeded || latest is null)
        {
            _botPluginCard.SetStatus("已安装", UiTheme.TextMuted);
            return true;
        }
        var installedCommit = inspection.InstallIdentity?.UpstreamCommit;
        if (string.IsNullOrWhiteSpace(installedCommit))
        {
            _botPluginCard.SetStatus("提交未知", UiTheme.Warning);
            return true;
        }
        var updateAvailable = latest.HasUpdateFor(installedCommit);
        _botPluginCard.SetStatus(updateAvailable ? "发现更新" : "已是最新",
            updateAvailable ? UiTheme.Success : StartOkColor);
        return true;
    }

    private void UpdateBotPluginLocalCard()
    {
        if (_botPluginCard is null || _botPluginCard.IsDisposed)
            return;
        var inspection = _botPluginInspection;
        if (inspection is null)
        {
            _botPluginCard.SetLocalState(BotPluginLocalState.Unknown);
        }
        else if (inspection.IsInstalled)
        {
            _botPluginCard.SetLocalState(
                BotPluginLocalState.Installed, inspection.InstallIdentity?.UpstreamCommit);
        }
        else if (inspection.PluginDirectoryExists || inspection.BotEnabled)
        {
            _botPluginCard.SetLocalState(BotPluginLocalState.NeedsRepair);
        }
        else
        {
            _botPluginCard.SetLocalState(BotPluginLocalState.NotInstalled);
        }
        RefreshBotPluginCardAction();
    }

    private BotPluginCardAction GetBotPluginCardAction()
    {
        if (_botPluginCheckState != BotPluginCheckState.Succeeded ||
            _botPluginLatestCheck is not { } latest ||
            _botPluginInspection is not { } inspection)
            return BotPluginCardAction.Check;
        if (!inspection.IsInstalled)
            return BotPluginCardAction.Install;
        return latest.HasUpdateFor(inspection.InstallIdentity?.UpstreamCommit)
            ? BotPluginCardAction.Update
            : BotPluginCardAction.Check;
    }

    private BotPluginUpdateCheck? GetReusableBotPluginUpdateCheck()
    {
        if (_botPluginCheckState != BotPluginCheckState.Succeeded ||
            _botPluginLatestCheck is not { } check)
            return null;
        var repository = BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl).Url;
        return string.Equals(check.Repository, repository, StringComparison.OrdinalIgnoreCase)
            ? check
            : null;
    }

    private void RefreshBotPluginCardAction()
    {
        if (_botPluginCard is null || _botPluginCard.IsDisposed)
            return;
        _botPluginCard.SetPrimaryAction(GetBotPluginCardAction());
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
        if (_botPluginOperationRunning || _backgroundCleanupRunning || _launcherUpdateOperationRunning)
            return;

        _startGameButton.Enabled = false;
        UpdateStartupCleanupRowVisibility();
        try
        {
            var runtimeTask = EnsureRuntimeAsync();
            // The launch request has been issued synchronously up to its first
            // await. Build the hidden feature pages incrementally while Steam,
            // EA and BFV are starting instead of at launcher startup.
            if (!runtimeTask.IsCompleted)
                StartFeaturePageBuild();
            if (await runtimeTask)
                _log.Info("TONGA runtime is ready; feature pages unlocked.");
        }
        finally
        {
            if (!_closing && !IsDisposed)
            {
                if (!_backgroundCleanupRunning)
                    _startGameButton.Enabled = true;
                UpdateStartPageState();
            }
        }
    }

    private async Task ReturnToMainMenuAsync()
    {
        if (HasJoinedRoom && !await ConfirmLeaveJoinedRoomAsync())
            return;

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

        // The page set must be complete before the gate opens. Normally it was
        // already built incrementally during the launch wait; this is the
        // synchronous fallback for a fast attach or an early link handler.
        EnsureFeaturePagesBuilt();
        _mainMenuTab ??= _pages.Find(PageIds.MainMenu)?.View
            ?? throw new InvalidOperationException("The main menu page is missing.");
        var featureViews = _pages.FeaturePages.Select(page => page.View).ToArray();

        // Unlocking and locking change the page set, navigation chrome and
        // status text together; compose that batch as one frame as well.
        BeginAtomicUiFrame();
        if (show)
        {
            // Add the feature pages and select the main menu before removing
            // the start page. Removing the selected start page first makes the
            // tab control jump to Settings and briefly paints that page.
            _featureUiShown = true;
            _navigationHistory.Clear();
            _tabs.SuspendLayout();
            try
            {
                for (var i = 0; i < featureViews.Length; i++)
                {
                    var page = featureViews[i];
                    if (!_tabs.TabPages.Contains(page))
                        _tabs.TabPages.Insert(i, page);
                }

                _tabs.SelectedTab = _mainMenuTab!;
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
            _navigationHistory.Clear();
            _roomSession.Clear();
            _joinedRoom.Clear();
            _lanJoinedRoom.Clear();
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
        _disconnectButton.Enabled = show;

        UpdateStatusLabels();
        UpdateStartPageState();
        // 解锁/锁定会同时改变页面集合、指令轨按钮和状态文本；一次整窗
        // 失效确保这些同步发生的布局变化不会留下遗漏的子窗口表面。
        Invalidate(true);

        if (show)
        {
            SchedulePagePrewarm();
            ScheduleUiCacheWarm();
        }
        else
            _prewarmer?.Reset();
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
            {
                _navigationHistory.Clear();
                _tabs.SelectedTab = _startTab;
            }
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
        MarkRuntimeSessionEndedSilently();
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

        if (_rcon?.IsAuthenticated == true)
            _startupCleanupSuggested = false;
        UpdateStartupCleanupRowVisibility();

        if (_cancelWaitButton?.Visible == true && !_startStatusFromState)
        {
            RefreshStartStatusText();
            return;
        }

        var running = BfvLocator.FindRunning();
        var now = DateTime.UtcNow;
        var pendingWithinWindow = running is null &&
                                  _pendingLaunch.TryBeginReuse(now, PendingLaunchReuseWindow, out _);
        var pendingReusable = pendingWithinWindow &&
                              _pendingLaunch.TryBeginReuse(
                                  now, PendingLaunchReuseWindow,
                                  GetEffectiveLaunchMethod(GetGamePathForEaac()), out _);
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
            else if (pendingWithinWindow)
            {
                status = "上一个启动请求仍在等待中，且使用的启动方式与当前不同；请切回原启动方式继续等待，或等待请求过期后再启动。";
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
        UpdateStartupCleanupRowVisibility();
    }

    private void SuggestStartupCleanup()
    {
        _startupCleanupSuggested = true;
        UpdateStartupCleanupRowVisibility();
    }

    private void UpdateStartupCleanupRowVisibility()
    {
        if (_startupCleanupSection is null || _startupCleanupSection.IsDisposed)
            return;

        var show = !_closing &&
                   _startupCleanupSuggested &&
                   _rcon?.IsAuthenticated != true;
        // Always assign: Visible is effective visibility when the start page
        // is hidden behind a feature page, so comparing it can skip turning
        // the row off while the start page is not selected.
        _startupCleanupSection.Visible = show;

        if (_cleanupProcessesButton is not null && !_cleanupProcessesButton.IsDisposed)
        {
            _cleanupProcessesButton.Enabled = show &&
                                              !_backgroundCleanupRunning &&
                                              !_botPluginOperationRunning &&
                                              (_launchWaitCts is not null || _startGameButton.Enabled);
        }
    }

    private async Task CleanupBackgroundProcessesAsync()
    {
        if (_closing || IsDisposed || _backgroundCleanupRunning || _botPluginOperationRunning ||
            _launcherUpdateOperationRunning)
        {
            return;
        }
        if (_launchWaitCts is null && !_startGameButton.Enabled)
        {
            UiMessageBox.Show(this,
                Loc.T("正在启动或连接游戏，请稍后重试。"),
                Loc.T("清理后台进程"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var waiting = _launchWaitCts is not null && !_launchWaitCts.IsCancellationRequested;
        if (!StartupCleanupDialog.Confirm(this, waiting))
            return;

        _backgroundCleanupRunning = true;
        _startGameButton.Enabled = false;
        _updateBotsButton.Enabled = false;
        _cleanupProcessesButton.Enabled = false;
        SetStartPageStatus("正在清理 BFV / EA 后台进程...", UiTheme.TextMuted);
        _log.Info("Background process cleanup requested by the user.");

        var gateHeld = false;
        try
        {
            if (waiting)
                CancelLaunchWait();

            // Cancellation releases the runtime gate; wait for that attempt to
            // finish before replacing its processes.
            await _runtimeGate.WaitAsync(_lifetime.Token);
            gateHeld = true;
            if (_closing || IsDisposed)
                return;

            var rcon = _rcon;
            _rcon = null;
            MarkRuntimeSessionEndedSilently();
            SuppressTrackedGameExitNotice();
            if (rcon is not null)
            {
                try { await rcon.DisposeAsync(); } catch { }
            }
            if (_featureUiShown)
                SetFeatureUi(false);
            RestoreEaac("Background process cleanup", showError: false);
            ResolvePendingLaunch("Background process cleanup");
            SetStartPageStatus("正在清理 BFV / EA 后台进程...", UiTheme.TextMuted);

            var result = await Task.Run(
                () => BackgroundProcessCleanup.Clean(_lifetime.Token),
                _lifetime.Token);
            if (_closing || IsDisposed)
                return;

            LogBackgroundCleanupResult(result);
            _startupCleanupSuggested = !result.Succeeded;
            UpdateStatusLabels();
            if (result.Succeeded)
            {
                if (result.HadTargets)
                    SetStartPageStatus("已清理 BFV / EA 后台进程，请重新启动游戏。", StartOkColor);
                else
                    SetStartPageStatus("没有检测到需要清理的 BFV / EA 后台进程。");
            }
            else
            {
                SetStartPageStatus("清理未完成；请手动退出 EA 或重启电脑后重试。", StartErrorColor);
            }
        }
        catch (OperationCanceledException) when (_closing || IsDisposed)
        {
        }
        catch (Exception ex)
        {
            if (!_closing && !IsDisposed)
            {
                _log.Error("Background process cleanup failed: " + ex.Message);
                _startupCleanupSuggested = true;
                SetStartPageStatus("清理后台进程失败，请重试。", StartErrorColor);
            }
        }
        finally
        {
            if (gateHeld)
                _runtimeGate.Release();
            _backgroundCleanupRunning = false;
            RestoreTrackedGameExitNoticeIfAlive();
            if (!_closing && !IsDisposed)
            {
                if (!_botPluginOperationRunning)
                {
                    _startGameButton.Enabled = true;
                    _updateBotsButton.Enabled = true;
                }
                UpdateStartupCleanupRowVisibility();
            }
        }
    }

    private void LogBackgroundCleanupResult(BackgroundProcessCleanupResult result)
    {
        var terminated = result.Processes.Count(item =>
            item.Outcome == BackgroundProcessTermination.Terminated);
        var alreadyExited = result.Processes.Count(item =>
            item.Outcome == BackgroundProcessTermination.AlreadyExited);
        _log.Info("Background process cleanup finished: " +
                  $"terminated={terminated}, alreadyExited={alreadyExited}, " +
                  $"failed={result.FailedProcessCount}, serviceFound={result.Service.Found}, " +
                  $"serviceStopped={result.Service.Stopped}.");
        foreach (var item in result.Processes.Where(item =>
                     item.Outcome == BackgroundProcessTermination.Failed))
        {
            _log.Warn($"Background process cleanup could not terminate {item.Name} " +
                      $"(PID {item.Id}): {item.Error ?? "unknown error"}");
        }
        if (!result.Service.Succeeded)
        {
            _log.Warn("Background process cleanup could not stop service " +
                      BackgroundProcessCleanup.EaBackgroundServiceName + ": " +
                      (result.Service.Error ?? "unknown error"));
        }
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

    private BfvLaunchMethod GetEffectiveLaunchMethod(string? gamePath)
    {
        var installKind = string.IsNullOrWhiteSpace(gamePath)
            ? BfvInstallKind.Unknown
            : BfvLocator.DetectInstallKind(gamePath);
        return BfvLaunchOptions.ResolveForSettings(
            BfvLaunchOptions.Normalize(_settings.LaunchMethod),
            installKind,
            _settings.CustomLaunchUri);
    }

    private string GetLaunchMethodDisplayName(BfvLaunchMethod method) =>
        method == BfvLaunchMethod.Custom
            ? Loc.T("自定义")
            : BfvLaunchOptions.GetDisplayName(method);

    private string GetLaunchUri(BfvLaunchMethod method) =>
        BfvLaunchOptions.GetUri(method, _settings.CustomLaunchUri);

    private void PersistLaunchSettings(string logMessage)
    {
        try
        {
            _settings.Save(_paths.LauncherSettingsPath);
            _log.Info(logMessage);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not save the launch method: " + ex.Message);
        }
    }

    private void SaveLaunchMethod(BfvLaunchMethod method)
    {
        var value = BfvLaunchOptions.ToSettingValue(method);
        if (string.Equals(_settings.LaunchMethod, value, StringComparison.OrdinalIgnoreCase))
            return;

        _settings.LaunchMethod = value;
        PersistLaunchSettings("Launch method selected: " + GetLaunchMethodDisplayName(method) + ".");
    }

    private void ShowLaunchMethodMenu()
    {
        if (_closing || _botPluginOperationRunning || _launchMethodMenu is { IsDisposed: false })
            return;

        var gamePath = GetGamePathForEaac();
        var installKind = string.IsNullOrWhiteSpace(gamePath)
            ? BfvInstallKind.Unknown
            : BfvLocator.DetectInstallKind(gamePath);
        var current = GetEffectiveLaunchMethod(gamePath);
        var steamAvailable = BfvLaunchOptions.IsSelectable(BfvLaunchMethod.Steam, installKind);
        var anchor = _startPageCanvas is { IsDisposed: false }
            ? _startPageCanvas.SplitButtonScreenBounds
            : _startGameButton.RectangleToScreen(_startGameButton.ClientRectangle);
        var menu = new LaunchMethodMenu(
            anchor,
            _startPageCanvas is { IsDisposed: false } ? _startPageCanvas.DeviceDpi : _startGameButton.DeviceDpi,
            current,
            steamAvailable,
            _settings.CustomLaunchUri);
        _launchMethodMenu = menu;
        menu.FormClosed += (_, _) =>
        {
            _launchMethodMenu = null;
            var selected = menu.SelectedMethod;
            var customUri = menu.CustomUri;
            menu.Dispose();
            if (_closing || IsDisposed)
                return;

            if (_startPageCanvas is { IsDisposed: false })
                _startPageCanvas.FocusStartPrimary();
            else
                _startGameButton.Focus();
            if (BfvLaunchOptions.IsValidCustomUri(customUri) &&
                !string.Equals(_settings.CustomLaunchUri, customUri, StringComparison.Ordinal))
            {
                _settings.CustomLaunchUri = customUri!;
                PersistLaunchSettings("Custom launch URI updated.");
            }

            if (selected is not null)
            {
                if (selected == BfvLaunchMethod.Custom &&
                    !BfvLaunchOptions.IsValidCustomUri(_settings.CustomLaunchUri))
                    return;
                SaveLaunchMethod(selected.Value);
            }

            UpdateStartPageState();
        };
        menu.Show(this);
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
