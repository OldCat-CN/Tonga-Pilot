using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private string? _dllHashCachePath;
    private DateTime _dllHashCacheWriteTimeUtc;
    private long _dllHashCacheLength;
    private string? _dllHashCacheValue;
    private string? _dllHashCacheError;
    private int _dllHashUpdateVersion;
    private UiTextBox _launcherUpdateRepositoryBox = null!;
    private Label _launcherUpdateRepositoryError = null!;
    private UiCheckBox _launcherUpdateAutoCheck = null!;

    private LauncherTabPage BuildSettingsTab()
    {
        var page = new LauncherTabPage("设置与诊断")
        {
            BackColor = Color.Transparent,
            AutoScroll = true,
            Padding = new Padding(8)
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            Padding = new Padding(4)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var row = 0;
        var pageTitle = new Label
        {
            Text = "设置与诊断",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        root.Controls.Add(pageTitle, 0, row);
        root.SetColumnSpan(pageTitle, 3);
        row++;

        var updateTitle = MakeSectionTitle("启动器更新");
        root.Controls.Add(updateTitle, 0, row);
        root.SetColumnSpan(updateTitle, 3);
        row++;

        _launcherUpdateRepositoryBox = new UiTextBox { Dock = DockStyle.Fill };
        _launcherUpdateRepositoryBox.TextChanged += (_, _) => ClearLauncherUpdateRepositoryError();
        _launcherUpdateRepositoryBox.Leave += (_, _) => TryValidateLauncherUpdateRepository(showError: true);
        var resetLauncherUpdateRepositoryButton = UiFactory.MakeSmallButton("恢复默认");
        resetLauncherUpdateRepositoryButton.Click += (_, _) =>
        {
            _launcherUpdateRepositoryBox.Text = LauncherUpdateRepository.DefaultUrl;
            ClearLauncherUpdateRepositoryError();
        };
        AddPathRow(root, row++, "更新仓库", _launcherUpdateRepositoryBox,
            resetLauncherUpdateRepositoryButton);

        _launcherUpdateRepositoryError = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.Error,
            Margin = new Padding(0, 0, 0, 4)
        };
        root.Controls.Add(_launcherUpdateRepositoryError, 1, row);
        root.SetColumnSpan(_launcherUpdateRepositoryError, 2);
        row++;
        var launcherUpdateHint = new Label
        {
            Text = "仅支持 GitHub 正式 Release；更新包含可执行文件，请只使用可信仓库。",
            Tag = "仅支持 GitHub 正式 Release；更新包含可执行文件，请只使用可信仓库。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 6)
        };
        root.Controls.Add(launcherUpdateHint, 1, row);
        root.SetColumnSpan(launcherUpdateHint, 2);
        row++;

        _launcherUpdateAutoCheck = new UiCheckBox
        {
            Text = "启动时自动检查更新",
            Tag = "启动时自动检查更新",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 4, 0, 4)
        };
        root.Controls.Add(new Label
        {
            Text = "更新检查",
            Tag = "更新检查",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 10, 0)
        }, 0, row);
        root.Controls.Add(_launcherUpdateAutoCheck, 1, row);
        row++;

        var envTitle = MakeSectionTitle("环境与连接");
        root.Controls.Add(envTitle, 0, row);
        root.SetColumnSpan(envTitle, 3);
        row++;

        _bfvPathBox = new UiTextBox { Dock = DockStyle.Fill };
        _autoFindBfvButton = UiFactory.MakeSmallButton("自动查找");
        _autoFindBfvButton.Click += (_, _) => AutoFindBfv();
        _browseBfvButton = UiFactory.MakeSmallButton("浏览...");
        _browseBfvButton.Click += (_, _) => BrowseBfv();
        AddPathRow(root, row++, "bfv.exe 路径", _bfvPathBox, _autoFindBfvButton, _browseBfvButton);

        _dllPathBox = new UiTextBox { Dock = DockStyle.Fill };
        _dllPathBox.Leave += (_, _) => UpdateDllHashLabel();
        _useDefaultDllButton = UiFactory.MakeSmallButton("使用默认版本");
        _useDefaultDllButton.Click += (_, _) => UseDefaultDll();
        _browseDllButton = UiFactory.MakeSmallButton("浏览...");
        _browseDllButton.Click += (_, _) => BrowseDll();
        AddPathRow(root, row++, "Tonga.dll 路径", _dllPathBox, _useDefaultDllButton, _browseDllButton);

        _dllHashLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Text = "SHA-256: —"
        };
        root.Controls.Add(_dllHashLabel, 1, row);
        root.SetColumnSpan(_dllHashLabel, 2);
        row++;

        _botPluginRepositoryBox = new UiTextBox { Dock = DockStyle.Fill };
        _botPluginRepositoryBox.TextChanged += (_, _) => ClearBotPluginRepositoryError();
        _botPluginRepositoryBox.Leave += (_, _) => TryValidateBotPluginRepository(showError: true);
        var resetBotRepositoryButton = UiFactory.MakeSmallButton("恢复默认");
        resetBotRepositoryButton.Click += (_, _) =>
        {
            _botPluginRepositoryBox.Text = BotPluginRepository.DefaultUrl;
            ClearBotPluginRepositoryError();
        };
        AddPathRow(root, row++, "人机仓库", _botPluginRepositoryBox, resetBotRepositoryButton);

        _botPluginRepositoryError = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.Error,
            Margin = new Padding(0, 0, 0, 4)
        };
        root.Controls.Add(_botPluginRepositoryError, 1, row);
        root.SetColumnSpan(_botPluginRepositoryError, 2);
        row++;

        _controlHostBox = new UiTextBox { Width = 190 };
        _controlPortNumeric = new UiNumericUpDown
        {
            Minimum = 0,
            Maximum = 65535,
            Size = new Size(90, UiTheme.InputHeight),
            Value = 0
        };
        var endpointFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        endpointFlow.Controls.Add(_controlHostBox);
        endpointFlow.Controls.Add(new Label { Text = "端口（0=自动）", AutoSize = true, Margin = new Padding(10, 0, 0, 0) });
        endpointFlow.Controls.Add(_controlPortNumeric);
        UiTheme.CenterFlowChildren(endpointFlow);
        root.Controls.Add(new Label { Text = "控制主机 / 端口", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(endpointFlow, 1, row);
        root.SetColumnSpan(endpointFlow, 2);
        row++;

        _rconAuthTimeoutNumeric = new UiNumericUpDown
        {
            Minimum = LauncherSettings.MinRconAuthTimeoutSeconds,
            Maximum = LauncherSettings.MaxRconAuthTimeoutSeconds,
            Size = new Size(90, UiTheme.InputHeight),
            Value = RconClient.DefaultAuthenticationTimeoutSeconds
        };
        var authTimeoutFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 3, 0, 3)
        };
        authTimeoutFlow.Controls.Add(_rconAuthTimeoutNumeric);
        UiTheme.CenterFlowChildren(authTimeoutFlow);
        root.Controls.Add(new Label { Text = "RCON 认证超时（秒）", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(authTimeoutFlow, 1, row);
        root.SetColumnSpan(authTimeoutFlow, 2);
        row++;

        _rconPasswordBox = new UiTextBox
        {
            Width = 300,
            UseSystemPasswordChar = true
        };
        _showRconPassword = new UiCheckBox { Text = "显示密码", AutoSize = true, Margin = new Padding(6, 5, 0, 0) };
        _showRconPassword.CheckedChanged += (_, _) =>
        {
            _rconPasswordBox.UseSystemPasswordChar = !_showRconPassword.Checked;
        };
        _applyRconButton = UiFactory.MakeSmallButton("保存 RCON 密码");
        _applyRconButton.Click += (_, _) => ApplyRconPassword();
        var rconFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        rconFlow.Controls.Add(_rconPasswordBox);
        rconFlow.Controls.Add(_showRconPassword);
        rconFlow.Controls.Add(_applyRconButton);
        UiTheme.CenterFlowChildren(rconFlow);
        root.Controls.Add(new Label { Text = "RCON 密码", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(rconFlow, 1, row);
        root.SetColumnSpan(rconFlow, 2);
        row++;

        _configPathLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted };
        _launcherSettingsPathLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted };
        _logPathLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted };
        _roomProfilePathLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted };
        _rulesProfilePathLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted };
        root.Controls.Add(new Label { Text = "TONGA 配置", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(_configPathLabel, 1, row);
        root.SetColumnSpan(_configPathLabel, 2);
        row++;
        root.Controls.Add(new Label { Text = "启动器设置", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(_launcherSettingsPathLabel, 1, row);
        root.SetColumnSpan(_launcherSettingsPathLabel, 2);
        row++;
        root.Controls.Add(new Label { Text = "启动器日志", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(_logPathLabel, 1, row);
        root.SetColumnSpan(_logPathLabel, 2);
        row++;
        root.Controls.Add(new Label { Text = "房间默认值", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(_roomProfilePathLabel, 1, row);
        root.SetColumnSpan(_roomProfilePathLabel, 2);
        row++;
        root.Controls.Add(new Label { Text = "服务器规则", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(_rulesProfilePathLabel, 1, row);
        root.SetColumnSpan(_rulesProfilePathLabel, 2);
        row++;

        _languageCombo = new HudComboBox
        {
            Width = 180,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 0, 0, 0)
        };
        foreach (var option in LauncherLocalization.SupportedLanguages)
            _languageCombo.Items.Add(option);
        _languageCombo.SelectedIndexChanged += (_, _) => OnLanguageSelectionChanged(_languageCombo);
        var languageFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 3, 0, 3)
        };
        languageFlow.Controls.Add(_languageCombo);
        UiTheme.CenterFlowChildren(languageFlow);
        root.Controls.Add(new Label { Text = "语言", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
        root.Controls.Add(languageFlow, 1, row);
        row++;

        var operationsTitle = MakeSectionTitle("操作");
        root.Controls.Add(operationsTitle, 0, row);
        root.SetColumnSpan(operationsTitle, 3);
        row++;
        var operations = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 2, 0, 6)
        };
        _attachFromSettingsButton = UiFactory.MakeSmallButton("连接 / 重新连接");
        _attachFromSettingsButton.Enabled = false;
        _attachFromSettingsButton.Click += async (_, _) => await EnsureRuntimeAsync();
        _disconnectButton = UiFactory.MakeSmallButton("断开 RCON");
        _disconnectButton.Enabled = false;
        _disconnectButton.Click += async (_, _) =>
        {
            var rcon = _rcon;
            if (rcon is null)
                return;
            _rcon = null;
            try { await rcon.DisposeAsync(); } catch { }
            RestoreEaac("RCON connection closed by user", showError: false);
            SetFeatureUi(false);
            _log.Info("RCON connection closed by user.");
        };
        var importLegacyHostButton = UiFactory.MakeSmallButton("导入 Tonga.cfg 主机默认值");
        importLegacyHostButton.Click += (_, _) => ImportLegacyHostDefaults();
        _saveSettingsButton = UiFactory.MakeSmallButton("保存启动器设置");
        _saveSettingsButton.Click += (_, _) =>
        {
            if (SaveLauncherSettingsFromUi())
                _log.Info("Launcher settings saved.");
        };
        _reloadConfigButton = UiFactory.MakeSmallButton("重新加载 Tonga.cfg");
        _reloadConfigButton.Click += (_, _) => ReloadConfig();
        _copyDiagnosticsButton = UiFactory.MakeSmallButton("复制诊断信息");
        _copyDiagnosticsButton.Click += (_, _) => CopyDiagnostics();
        _openDataButton = UiFactory.MakeSmallButton("打开 TONGA 数据目录");
        _openDataButton.Click += (_, _) => OpenDataDirectory();
        var openLauncherDirButton = UiFactory.MakeSmallButton("打开启动器目录");
        openLauncherDirButton.Click += (_, _) => OpenLauncherDirectory();
        _openLogButton = UiFactory.MakeSmallButton("打开启动器日志");
        _openLogButton.Click += (_, _) => OpenLauncherLog();
        var boundaryHelpButton = UiFactory.MakeSmallButton("协议与边界说明...");
        boundaryHelpButton.Click += (_, _) => ShowProtocolHelp();

        operations.Controls.Add(_attachFromSettingsButton);
        operations.Controls.Add(_disconnectButton);
        operations.Controls.Add(importLegacyHostButton);
        operations.Controls.Add(_saveSettingsButton);
        operations.Controls.Add(_reloadConfigButton);
        operations.Controls.Add(_copyDiagnosticsButton);
        operations.Controls.Add(_openDataButton);
        operations.Controls.Add(openLauncherDirButton);
        operations.Controls.Add(_openLogButton);
        operations.Controls.Add(boundaryHelpButton);
        UiTheme.CenterFlowChildren(operations);
        root.Controls.Add(operations, 0, row);
        root.SetColumnSpan(operations, 3);
        row++;

        page.Controls.Add(root);
        return page;
    }

    private const string ProtocolBoundarySource =
        "Tonga-Pilot 需要本机已安装的 BFV、Tonga.dll 和 TONGA 服务。\r\n" +
        "启动游戏时会临时调整 EAAC 文件，注入成功后恢复；返回启动页或退出时也会恢复。\r\n" +
        "只有连接认证成功后，才会显示在线和局域网功能。\r\n" +
        "局域网运行时模式需要双方使用支持该模式的 Tonga.dll；跨网段、IPv6 和绕过 EA/Steam 的完全离线模式不在当前范围内。\r\n" +
        "关闭启动器会断开连接，但不会关闭 BFV。";

    private void ShowProtocolHelp()
    {
        UiPrompt.Info(this, Loc.T("协议与边界说明"), Loc.T(ProtocolBoundarySource));
    }

    private static Label MakeSectionTitle(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 12, 0, 4)
        };
    }

    private static void AddPathRow(TableLayoutPanel table, int row, string label, UiTextBox box, params Button[] buttons)
    {
        table.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 10, 0)
        }, 0, row);
        UiTheme.CenterRowControl(box, stretchWidth: true);
        table.Controls.Add(box, 1, row);
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false
        };
        foreach (var button in buttons)
            flow.Controls.Add(button);
        UiTheme.CenterFlowChildren(flow);
        table.Controls.Add(flow, 2, row);
    }

    private void BindSettingsUi()
    {
        _botPluginRepositoryBox.Text = BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl).Url;
        ClearBotPluginRepositoryError();
        _launcherUpdateRepositoryBox.Text =
            LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl).Url;
        _launcherUpdateAutoCheck.Checked = _settings.AutoCheckLauncherUpdates;
        ClearLauncherUpdateRepositoryError();
        _configPathLabel.Text = _paths.ConfigPath;
        _launcherSettingsPathLabel.Text = _paths.LauncherSettingsPath;
        _logPathLabel.Text = _paths.LauncherLogPath;
        _roomProfilePathLabel.Text = _paths.RoomProfilePath;
        _rulesProfilePathLabel.Text = _paths.ServerSettingsProfilePath;
        SyncLanguageSelectors();
        UpdateDllHashLabel();
    }

    private void OnLanguageSelectionChanged(ComboBox source)
    {
        if (_initializing || _applyingLanguage ||
            source.SelectedItem is not LauncherLanguageOption option ||
            string.Equals(_settings.Language, option.Code, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var totalWatch = Stopwatch.StartNew();
        _settings.Language = option.Code;
        LauncherLocalization.SetLanguage(option.Code);
        ApplyLanguage();

        try
        {
            _settings.Save(_paths.LauncherSettingsPath);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not save launcher language: " + ex.Message);
        }
        _log.Info($"Launcher language changed to {option.Code} in {totalWatch.ElapsedMilliseconds} ms.");
    }

    private bool TryValidateBotPluginRepository(bool showError)
    {
        if (BotPluginRepository.TryParse(_botPluginRepositoryBox.Text, out _))
        {
            ClearBotPluginRepositoryError();
            return true;
        }
        if (!showError)
            return false;
        _botPluginRepositoryError.Tag = "请输入有效的 GitHub 或 CNB 仓库地址";
        _botPluginRepositoryError.Text = Loc.T("请输入有效的 GitHub 或 CNB 仓库地址");
        return false;
    }

    private void ClearBotPluginRepositoryError()
    {
        if (_botPluginRepositoryError is null || _botPluginRepositoryError.IsDisposed)
            return;
        _botPluginRepositoryError.Tag = null;
        _botPluginRepositoryError.Text = string.Empty;
    }

    private bool TryValidateLauncherUpdateRepository(bool showError)
    {
        if (LauncherUpdateRepository.TryParse(_launcherUpdateRepositoryBox.Text, out _))
        {
            ClearLauncherUpdateRepositoryError();
            return true;
        }
        if (!showError)
            return false;
        const string source = "请输入有效的 GitHub 仓库地址（owner/repo 或 HTTPS）。";
        _launcherUpdateRepositoryError.Tag = source;
        _launcherUpdateRepositoryError.Text = Loc.T(source);
        return false;
    }

    private void ClearLauncherUpdateRepositoryError()
    {
        if (_launcherUpdateRepositoryError is null || _launcherUpdateRepositoryError.IsDisposed)
            return;
        _launcherUpdateRepositoryError.Tag = null;
        _launcherUpdateRepositoryError.Text = string.Empty;
    }

    private void SyncLanguageSelectors()
    {
        var previous = _applyingLanguage;
        _applyingLanguage = true;
        try
        {
            SelectLanguageOption(_languageCombo);
            SelectLanguageOption(_statusLanguageCombo);
        }
        finally
        {
            _applyingLanguage = previous;
        }
    }

    private void SelectLanguageOption(ComboBox? combo)
    {
        if (combo is null)
            return;

        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is LauncherLanguageOption option &&
                string.Equals(option.Code, _settings.Language, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private void UpdateDllHashLabel()
    {
        if (_dllHashLabel is null || _dllPathBox is null)
            return;

        var version = ++_dllHashUpdateVersion;
        var path = _dllPathBox.Text.Trim();
        var source = DescribeDllSource(path);
        if (string.IsNullOrEmpty(path))
        {
            _dllHashCachePath = null;
            _dllHashCacheValue = null;
            _dllHashCacheError = null;
            _dllHashLabel.Text = source + "  |  " + Loc.T("SHA-256: (文件不存在)");
            _dllHashLabel.ForeColor = UiTheme.TextMuted;
            return;
        }

        DateTime writeTime;
        long length;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                _dllHashCachePath = path;
                _dllHashCacheLength = 0;
                _dllHashCacheWriteTimeUtc = DateTime.MinValue;
                _dllHashCacheValue = null;
                _dllHashCacheError = null;
                _dllHashLabel.Text = source + "  |  " + Loc.T("SHA-256: (文件不存在)");
                _dllHashLabel.ForeColor = UiTheme.TextMuted;
                return;
            }

            writeTime = info.LastWriteTimeUtc;
            length = info.Length;
        }
        catch (Exception ex)
        {
            _dllHashCachePath = null;
            _dllHashCacheValue = null;
            _dllHashCacheError = ex.Message;
            _dllHashLabel.Text = source + "  |  " + Loc.F("SHA-256: 无法读取文件 ({0})", ex.Message);
            _dllHashLabel.ForeColor = UiTheme.Error;
            return;
        }

        if (!string.Equals(_dllHashCachePath, path, StringComparison.OrdinalIgnoreCase) ||
            _dllHashCacheLength != length ||
            _dllHashCacheWriteTimeUtc != writeTime)
        {
            // Hashing the shipped runtime is several megabytes of disk I/O;
            // never do it on the UI thread during startup or language changes.
            _dllHashLabel.Text = source + "  |  SHA-256: …";
            _dllHashLabel.ForeColor = UiTheme.TextMuted;
            _ = UpdateDllHashAsync(version, path, source, writeTime, length);
            return;
        }

        ApplyDllHashLabel(source, _dllHashCacheValue, _dllHashCacheError);
    }

    private async Task UpdateDllHashAsync(int version, string path, string source, DateTime writeTime, long length)
    {
        var result = await Task.Run(() =>
        {
            try
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                return (Hash: Convert.ToHexString(SHA256.HashData(stream)), Error: (string?)null);
            }
            catch (Exception ex)
            {
                return (Hash: (string?)null, Error: (string?)ex.Message);
            }
        });

        if (version != _dllHashUpdateVersion || _closing || IsDisposed)
            return;

        _dllHashCachePath = path;
        _dllHashCacheLength = length;
        _dllHashCacheWriteTimeUtc = writeTime;
        _dllHashCacheValue = result.Hash;
        _dllHashCacheError = result.Error;
        if (_dllHashLabel is { IsDisposed: false })
            ApplyDllHashLabel(source, result.Hash, result.Error);
    }

    private void ApplyDllHashLabel(string source, string? value, string? error)
    {
        if (_dllHashLabel is null || _dllHashLabel.IsDisposed)
            return;

        if (error is not null)
        {
            _dllHashLabel.Text = source + "  |  " + Loc.F("SHA-256: 无法读取文件 ({0})", error);
            _dllHashLabel.ForeColor = UiTheme.Error;
        }
        else
        {
            _dllHashLabel.Text = source + "  |  SHA-256: " + value;
            _dllHashLabel.ForeColor = UiTheme.TextMuted;
        }
    }

    private string DescribeDllSource(string path)
    {
        if (IsSamePath(path, _paths.LauncherRuntimeDllPath))
            return Loc.T("来源: 启动器目录");
        if (IsSamePath(path, _paths.InstalledRuntimeDllPath))
            return Loc.T("来源: TONGA 数据目录");
        return Loc.T("来源: 自定义路径");
    }

    private static bool IsSamePath(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(left.Trim()),
                Path.GetFullPath(right.Trim()),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void AutoFindBfv()
    {
        var found = BfvLocator.FindInstalled();
        if (string.IsNullOrWhiteSpace(found))
        {
            UiMessageBox.Show(this, Loc.T("未找到 bfv.exe，请手动选择游戏文件。"),
                Loc.T("查找 BFV"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _bfvPathBox.Text = found;
        _gamePath = found;
        _settings.BfvPath = found;
        _log.Info("BFV located: " + found);
    }

    private void BrowseBfv()
    {
        using var dialog = new OpenFileDialog
        {
            Title = Loc.T("选择 bfv.exe"),
            Filter = Loc.T("bfv.exe|bfv.exe|可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*"),
            CheckFileExists = true,
            Multiselect = false
        };
        try
        {
            var current = BfvLocator.NormalizeGamePath(_bfvPathBox.Text);
            if (!string.IsNullOrWhiteSpace(current))
                dialog.InitialDirectory = Path.GetDirectoryName(current);
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        _bfvPathBox.Text = dialog.FileName;
        _gamePath = dialog.FileName;
        _settings.BfvPath = dialog.FileName;
        _log.Info("BFV path set by user.");
    }

    private void UseDefaultDll()
    {
        var found = _paths.FindRuntimeDll();
        if (string.IsNullOrWhiteSpace(found))
        {
            UiMessageBox.Show(this, Loc.T("未找到 Tonga.dll，请手动选择运行时文件。"),
                "Tonga.dll", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _dllPathBox.Text = found;
        _runtimeDllPath = found;
        _settings.TongaDllPath = found;
        _settings.TongaDllPathExplicit = false;
        UpdateDllHashLabel();
    }

    private void BrowseDll()
    {
        using var dialog = new OpenFileDialog
        {
            Title = Loc.T("选择 Tonga.dll"),
            Filter = Loc.T("Tonga.dll|Tonga.dll|DLL 文件 (*.dll)|*.dll|所有文件 (*.*)|*.*"),
            CheckFileExists = true,
            Multiselect = false
        };
        try
        {
            var current = _dllPathBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(current) && File.Exists(current))
                dialog.InitialDirectory = Path.GetDirectoryName(current);
            else
                dialog.InitialDirectory = _paths.RoamingDirectory;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        _dllPathBox.Text = dialog.FileName;
        _runtimeDllPath = dialog.FileName;
        _settings.TongaDllPath = dialog.FileName;
        _settings.TongaDllPathExplicit = true;
        UpdateDllHashLabel();
        _log.Info("Tonga.dll path set by user.");
    }

    private void ApplyRconPassword()
    {
        var newPassword = _rconPasswordBox.Text;
        if (string.IsNullOrEmpty(newPassword))
        {
            if (UiMessageBox.Show(this,
                    Loc.T("当前密码为空，生成新密码并保存？"),
                    Loc.T("RCON 密码"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            _config.RconPassword = string.Empty;
            newPassword = _config.EnsureRconPassword();
            _rconPasswordBox.Text = newPassword;
        }

        if (string.Equals(newPassword, _config.RconPassword, StringComparison.Ordinal))
        {
            _log.Info("RCON password unchanged.");
            return;
        }

        if (UiMessageBox.Show(this, Loc.T("重启游戏后生效。"),
                Loc.T("保存 RCON 密码"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            _config.RconPassword = newPassword;
            TongaConfigStore.Save(_config, _paths);
            _log.Info("RCON password written to Tonga.cfg (value hidden).");
        }
        catch (Exception ex)
        {
            _log.Error("Could not save RCON password: " + ex.Message);
            UiMessageBox.Show(this, Loc.T("无法保存配置，请检查文件权限后重试。"),
                Loc.T("保存 RCON 密码"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ReloadConfig()
    {
        try
        {
            _config = TongaConfig.Load(_paths);
            _configLoadErrors.Clear();
            _rconPasswordBox.Text = _config.RconPassword;
            _pages.BindFromSettings();
            _log.Info("Tonga.cfg reloaded.");
            UpdateStatusLabels();
        }
        catch (Exception ex)
        {
            _log.Error("Could not reload Tonga.cfg: " + ex.Message);
            UiMessageBox.Show(this, Loc.T("重新加载配置失败，请重试。"),
                Loc.T("TONGA 配置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ImportLegacyHostDefaults()
    {
        if (!File.Exists(_paths.ConfigPath))
        {
            UiMessageBox.Show(this, Loc.T("未找到 Tonga.cfg。"), Loc.T("导入旧版主机默认值"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (UiMessageBox.Show(this,
                Loc.T("将从 Tonga.cfg 导入服务器名称、人数、刷新率、兵力值、回合时间和准备阶段等非密码字段到启动器配置；不会修改 Tonga.cfg，也不会导入加入密码或 RCON 密码。继续？"),
                Loc.T("导入旧版主机默认值"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            var legacy = TongaConfig.Load(_paths);
            var imported = LegacyTongaHostImport.ReadNonSecretHostDefaults(legacy);
            var room = _roomProfile.Clone();
            room.ServerName = imported.ServerName;
            room.MaxPlayers = imported.MaxPlayers;
            room.TickRate = imported.TickRate;
            room.IsSpectator = imported.IsSpectator;

            var rules = _serverSettingsProfile.Clone();
            rules.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey],
                imported.TicketCountScale);
            rules.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey],
                imported.RoundTimeLimit);
            rules.SetBoolean(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey],
                imported.DisablePreRound);

            if (File.Exists(_paths.RoomProfilePath))
                File.Copy(_paths.RoomProfilePath, _paths.RoomProfilePath + ".bak", overwrite: true);
            if (File.Exists(_paths.ServerSettingsProfilePath))
                File.Copy(_paths.ServerSettingsProfilePath, _paths.ServerSettingsProfilePath + ".bak", overwrite: true);

            LauncherRoomProfileStore.Save(_paths.RoomProfilePath, room);
            ServerSettingsProfileStore.Save(_paths.ServerSettingsProfilePath, rules);
            _roomProfile = room;
            _serverSettingsProfile = rules;
            _pages.BindFromSettings();
            _log.Info("Imported non-secret host defaults from Tonga.cfg (passwords not imported).");
            UiMessageBox.Show(this,
                Loc.T("已导入 Tonga.cfg 的非密码主机默认值；不会导入密码。"),
                Loc.T("导入旧版主机默认值"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _log.Error("Could not import Tonga.cfg host defaults: " + ex.Message);
            UiMessageBox.Show(this, Loc.T("无法读取 Tonga.cfg，请检查文件后重试。"),
                Loc.T("导入旧版主机默认值"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void CopyDiagnostics()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("Tonga-Pilot (independent rewrite) " + (Application.ProductVersion ?? "?"));
            sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("OS: " + Environment.OSVersion);
            sb.AppendLine("64-bit process: " + Environment.Is64BitProcess);
            sb.AppendLine("Tonga.cfg: " + _paths.ConfigPath);
            sb.AppendLine("Launcher settings: " + _paths.LauncherSettingsPath);
            sb.AppendLine("Launcher log: " + _paths.LauncherLogPath);
            sb.AppendLine("Launcher data: " + _paths.LauncherDataDirectory);
            sb.AppendLine("Room profile: " + _paths.RoomProfilePath);
            sb.AppendLine("Server rules profile: " + _paths.ServerSettingsProfilePath);
            sb.AppendLine("Portable launcher mode: " + (_paths.IsPortableLauncherData ? "yes" : "no"));
            sb.AppendLine("BFV path: " + (_bfvPathBox.Text.Trim().Length == 0 ? "(not set)" : _bfvPathBox.Text.Trim()));
            sb.AppendLine("Bot plugin repository: " +
                          BotPluginRepository.Resolve(_settings.BotPluginRepositoryUrl).Url);
            sb.AppendLine("Launcher update repository: " +
                          LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl).Url);
            sb.AppendLine("Auto check launcher updates: " +
                          (_settings.AutoCheckLauncherUpdates ? "yes" : "no"));
            var running = BfvLocator.FindRunning();
            sb.AppendLine("Running BFV: " + (running is null
                ? "no"
                : $"PID {running.Pid}, Tonga.dll={running.TongaModuleState}, EAAC={BfvLocator.IsEaacActive()}"));
            sb.AppendLine("EAAC processes: " + string.Join(", ", BfvLocator.GetEaacProcessNames()));
            sb.AppendLine("Tonga.dll path: " + (_dllPathBox.Text.Trim().Length == 0 ? "(not set)" : _dllPathBox.Text.Trim()));
            sb.AppendLine("Tonga.dll source: " + DescribeDllSource(_dllPathBox.Text.Trim()));
            sb.AppendLine("Tonga.dll default locations: launcher=" + _paths.LauncherRuntimeDllPath +
                          "; TONGA data=" + _paths.InstalledRuntimeDllPath);
            sb.AppendLine("Tonga.dll SHA-256: " + (File.Exists(_dllPathBox.Text.Trim()) ? ComputeSha256(_dllPathBox.Text.Trim()) : "not found"));
            sb.AppendLine("Control endpoint: " + (_controlHostBox.Text.Trim().Length == 0 ? "127.0.0.1" : _controlHostBox.Text.Trim()) + ":" +
                          (_controlPort == 0 ? "(auto)" : _controlPort.ToString()));
            sb.AppendLine("RCON auth timeout: " + (int)_rconAuthTimeoutNumeric.Value + " s");
            sb.AppendLine("RCON status: " + (_rcon is null ? "not connected" : (_rcon.IsAuthenticated ? "authenticated" : "disconnected")));
            sb.AppendLine("Server directory: " + _directoryStatus.RoomCount + " rooms; " + _directoryStatus.Text);
            var eaacPath = GetGamePathForEaac();
            sb.AppendLine("EAAC handling: temporary rename implemented (active exe <-> .bak); current=" +
                          (eaacPath is null
                              ? "BFV path unavailable"
                              : EaacBypass.IsTemporarilyDisabled(eaacPath)
                                  ? "temporarily disabled (.bak present)"
                                  : "normal or not installed"));

            Clipboard.SetText(sb.ToString());
            _log.Info("Diagnostics copied (no passwords included).");
        }
        catch (Exception ex)
        {
            _log.Error("Could not copy diagnostics: " + ex.Message);
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private void OpenDataDirectory()
    {
        try
        {
            if (!Directory.Exists(_paths.RoamingDirectory))
            {
                UiMessageBox.Show(this, Loc.T("TONGA 数据目录不存在。"),
                    Loc.T("TONGA 数据目录"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Process.Start(new ProcessStartInfo(_paths.RoamingDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn("Could not open TONGA data directory: " + ex.Message);
        }
    }

    private void OpenLauncherDirectory()
    {
        try
        {
            if (Directory.Exists(_paths.BaseDirectory))
            {
                Process.Start(new ProcessStartInfo(_paths.BaseDirectory) { UseShellExecute = true });
                return;
            }

            UiMessageBox.Show(this, Loc.T("启动器目录不存在。"),
                Loc.T("启动器目录"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not open launcher directory: " + ex.Message);
        }
    }

    private void OpenLauncherLog()
    {
        try
        {
            if (File.Exists(_paths.LauncherLogPath))
            {
                Process.Start(new ProcessStartInfo(_paths.LauncherLogPath) { UseShellExecute = true });
                return;
            }

            if (Directory.Exists(_paths.LauncherDataDirectory))
            {
                Process.Start(new ProcessStartInfo(_paths.LauncherDataDirectory) { UseShellExecute = true });
                return;
            }

            UiMessageBox.Show(this, Loc.T("启动器日志尚未创建。"), Loc.T("启动器日志"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not open launcher log: " + ex.Message);
        }
    }
}
