using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class ServerSettingsPage : AppPage
{
    private const string RawCategory = "Raw";
    private static readonly string[] CategoryOrder = { "Advanced", "Rules", "Weapons", "Vehicles", "Classes", RawCategory };

    private static readonly Dictionary<string, string> CategorySources = new()
    {
        ["Advanced"] = "高级",
        ["Rules"] = "规则",
        ["Weapons"] = "武器",
        ["Vehicles"] = "载具",
        ["Classes"] = "兵种",
        [RawCategory] = "原始文本"
    };

    private readonly ToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _runtimeTimer = new() { Interval = 1000 };
    private readonly Dictionary<string, UiCheckBox> _boolChecks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiSnapSlider> _ruleSliders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiNumericUpDown> _ruleNumerics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _ruleLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _categoryButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Control> _categoryPanels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _groupHeadings = new(StringComparer.Ordinal);

    private ServerSettingsProfile _profile;
    private UiTextBox _rawTextBox = null!;
    private Panel _contentHost = null!;
    private Label _titleLabel = null!;
    private Label _pathLabel = null!;
    private Label _runtimeLabel = null!;
    private Label _applyHintLabel = null!;
    private Label _statusLabel = null!;
    private Label _dirtyLabel = null!;
    private Button _saveButton = null!;
    private Button _applyButton = null!;
    private Button _reloadButton = null!;
    private Button _defaultsButton = null!;
    private Button _importLegacyButton = null!;
    private Button _adoptRawButton = null!;
    private Label _rawUnknownLabel = null!;
    private string _activeCategory = string.Empty;
    private string _statusSource = "尚未载入服务器规则。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private bool _dirty;
    private bool _suppressChanges;
    private bool _rawTextDirty;
    private string _baseProfileSignature = string.Empty;

    public ServerSettingsPage(ILauncherHost host)
        : base(PageIds.ServerSettings, "服务器设置", host)
    {
        _profile = Host.ServerSettingsProfile.Clone();
        _baseProfileSignature = Host.ServerSettingsProfile.FormatText();
        View.AutoScroll = false;

        BuildUi();
        RefreshLanguage();
        RefreshControlsFromProfile(refreshRawText: true);
        ShowCategory("Advanced", force: true);
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        SetStatus("已载入启动器规则配置。", UiTheme.TextMuted);

        _runtimeTimer.Tick += (_, _) => RefreshRuntimeStatus();
    }

    public override void OnActivated()
    {
        var sharedSignature = Host.ServerSettingsProfile.FormatText();
        if (!_dirty)
        {
            _profile = Host.ServerSettingsProfile.Clone();
            _baseProfileSignature = sharedSignature;
            RefreshControlsFromProfile(refreshRawText: true);
            SetDirty(false);
            SetStatus("已载入启动器规则配置。", UiTheme.TextMuted);
        }
        else if (!string.Equals(sharedSignature, _baseProfileSignature, StringComparison.Ordinal) &&
                 UiMessageBox.Show(View,
                     Loc.T("规则配置已在其他页面更新。当前有未保存修改，是否重新载入并丢弃这些修改？"),
                     Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            _profile = Host.ServerSettingsProfile.Clone();
            _baseProfileSignature = sharedSignature;
            _rawTextDirty = false;
            RefreshControlsFromProfile(refreshRawText: true);
            SetDirty(false);
            SetStatus("已重新载入启动器规则配置。", UiTheme.TextMuted);
        }

        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        _runtimeTimer.Start();
    }

    public override void OnDeactivated()
    {
        _runtimeTimer.Stop();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            _runtimeTimer.Stop();
        UpdateApplyAvailability();
    }

    public override void BindFromSettings()
    {
        if (_dirty)
            return;
        _profile = Host.ServerSettingsProfile.Clone();
        RefreshControlsFromProfile(refreshRawText: true);
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
    }

    public override void RefreshLanguage()
    {
        _titleLabel.Text = Loc.T("服务器设置");
        _pathLabel.Text = Loc.F("启动器规则配置: {0}", Host.Paths.ServerSettingsProfilePath);
        _saveButton.Text = Loc.T("保存规则");
        _applyButton.Text = Loc.T("应用到主机");
        _reloadButton.Text = Loc.T("重新载入");
        _defaultsButton.Text = Loc.T("恢复默认");
        _importLegacyButton.Text = Loc.T("从旧 ServerSettings.txt 导入");
        _adoptRawButton.Text = Loc.T("解析并应用到表单");

        foreach (var pair in _categoryButtons)
        {
            if (CategorySources.TryGetValue(pair.Key, out var source))
                pair.Value.Text = Loc.T(source);
        }

        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (_boolChecks.TryGetValue(definition.Key, out var check))
                check.Text = Loc.T(definition.Label);
            if (_ruleLabels.TryGetValue(definition.Key, out var label))
                label.Text = Loc.T(definition.Label);
        }

        foreach (var group in new[] { ServerSettingGroup.Advanced, ServerSettingGroup.Rules, ServerSettingGroup.Weapons, ServerSettingGroup.Vehicles, ServerSettingGroup.Classes })
        {
            if (!_groupHeadings.TryGetValue(group.ToString(), out var heading))
                continue;
            if (CategorySources.TryGetValue(group.ToString(), out var source))
            {
                heading.Text = Loc.F("{0}（{1} 项）", Loc.T(source),
                    ServerSettingsCatalog.InGroup(group).Count());
            }
        }

        RefreshDirtyLabel();
        RefreshStatus();
        RefreshRuntimeStatus();
        UpdateApplyAvailability();
        ApplyTooltips();
    }

    public override bool ConfirmClose()
    {
        if (!_dirty)
            return true;

        var result = UiMessageBox.Show(Host.UiRoot,
            Loc.T("服务器规则有未保存的修改。是否保存后退出？选择“否”将丢弃修改。"),
            Loc.T("服务器设置"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (result == DialogResult.Cancel)
            return false;
        if (result == DialogResult.No)
            return true;
        return SaveCurrentProfile(showStatus: true);
    }

    public override void Dispose()
    {
        _runtimeTimer.Stop();
        _runtimeTimer.Dispose();
        _toolTip.Dispose();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildHeader(), 0, 0);
        root.SetColumnSpan(root.GetControlFromPosition(0, 0)!, 2);
        root.Controls.Add(BuildCategoryRail(), 0, 1);
        root.Controls.Add(BuildContentHost(), 1, 1);

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 6, 0, 0),
            MaximumSize = new Size(1100, 0)
        };
        root.Controls.Add(_statusLabel, 0, 2);
        root.SetColumnSpan(_statusLabel, 2);

        View.Controls.Add(root);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8),
            Padding = new Padding(0)
        };
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _titleLabel = new Label
        {
            Text = "服务器设置",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 0, 12, 2)
        };
        header.Controls.Add(_titleLabel, 0, 0);

        _pathLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(1100, 0),
            Margin = new Padding(0, 0, 0, 2)
        };
        header.Controls.Add(_pathLabel, 0, 1);

        _runtimeLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(1100, 0),
            Margin = new Padding(0, 0, 0, 2)
        };
        header.Controls.Add(_runtimeLabel, 0, 2);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        _saveButton = UiFactory.MakeActionButton("保存规则");
        _saveButton.Click += (_, _) => SaveCurrentProfile();
        _applyButton = UiFactory.MakeActionButton("应用到主机");
        _applyButton.Click += async (_, _) => await ApplyAsync();
        _reloadButton = UiFactory.MakeSmallButton("重新载入");
        _reloadButton.Click += (_, _) => ReloadFromHost(confirmUnsaved: true);
        _defaultsButton = UiFactory.MakeSmallButton("恢复默认");
        _defaultsButton.Click += (_, _) => RestoreDefaults();
        actions.Controls.Add(_saveButton);
        actions.Controls.Add(_applyButton);
        actions.Controls.Add(_reloadButton);
        actions.Controls.Add(_defaultsButton);
        header.Controls.Add(actions, 0, 3);

        _applyHintLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(1100, 0),
            Margin = new Padding(0, 4, 0, 0)
        };
        header.Controls.Add(_applyHintLabel, 0, 4);
        header.RowCount = 5;
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return header;
    }

    private Control BuildCategoryRail()
    {
        var rail = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(0)
        };
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var buttons = new FlowLayoutPanel
        {
            Name = "CategoryButtons",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        foreach (var key in CategoryOrder)
        {
            var button = UiFactory.MakeSmallButton(CategorySources[key]);
            button.Width = 160;
            button.Height = 36;
            button.Margin = new Padding(0, 0, 0, 6);
            button.Click += (_, _) => ShowCategory(key);
            _categoryButtons[key] = button;
            buttons.Controls.Add(button);
        }

        rail.Controls.Add(buttons, 0, 0);

        _dirtyLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0)
        };
        rail.Controls.Add(_dirtyLabel, 0, 1);
        return rail;
    }

    private Control BuildContentHost()
    {
        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        foreach (var group in new[] { ServerSettingGroup.Advanced, ServerSettingGroup.Rules, ServerSettingGroup.Weapons, ServerSettingGroup.Vehicles, ServerSettingGroup.Classes })
        {
            _categoryPanels[group.ToString()] = group == ServerSettingGroup.Rules
                ? BuildRulesPanel(group)
                : BuildBooleanPanel(group);
            _contentHost.Controls.Add(_categoryPanels[group.ToString()]);
        }

        _categoryPanels[RawCategory] = BuildRawPanel();
        _contentHost.Controls.Add(_categoryPanels[RawCategory]);
        foreach (var panel in _categoryPanels.Values)
            panel.Visible = false;
        return _contentHost;
    }

    private Control BuildBooleanPanel(ServerSettingGroup group)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var heading = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(4, 0, 0, 8)
        };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        _groupHeadings[group.ToString()] = heading;

        var definitions = ServerSettingsCatalog.InGroup(group).ToArray();
        for (var index = 0; index < definitions.Length; index++)
        {
            var definition = definitions[index];
            var check = new UiCheckBox
            {
                Text = definition.Label,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 30,
                Margin = new Padding(4, 2, 4, 2)
            };
            check.CheckedChanged += (_, _) => OnStructuredChanged();
            _boolChecks[definition.Key] = check;
            layout.Controls.Add(check, index % 2, 1 + index / 2);
        }

        return layout;
    }

    private Control BuildRulesPanel(ServerSettingGroup group)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var heading = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(4, 0, 0, 8)
        };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 3);
        _groupHeadings[group.ToString()] = heading;

        var row = 1;
        foreach (var definition in ServerSettingsCatalog.InGroup(group))
        {
            var label = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = UiTheme.TextPrimary,
                BackColor = Color.Transparent,
                Margin = new Padding(4, 0, 10, 0)
            };
            _ruleLabels[definition.Key] = label;

            var slider = new UiSnapSlider(
                0,
                300,
                1,
                " %",
                unlimitedAtZero: definition.Key == ServerSettingsCatalog.TicketCountScaleKey);
            _ruleSliders[definition.Key] = slider;

            var numeric = UiFactory.MakeNumeric(0, 300);
            numeric.Width = 86;
            numeric.MinimumSize = new Size(72, UiTheme.InputHeight);
            numeric.Margin = new Padding(8, 0, 0, 0);
            _ruleNumerics[definition.Key] = numeric;

            slider.ValueChanged += (_, _) =>
            {
                if (_suppressChanges)
                    return;
                var value = slider.Value;
                _suppressChanges = true;
                numeric.Value = value;
                _suppressChanges = false;
                OnStructuredChanged();
            };
            numeric.ValueChanged += (_, _) =>
            {
                if (_suppressChanges)
                    return;
                _suppressChanges = true;
                slider.Value = (int)Math.Round(numeric.Value);
                _suppressChanges = false;
                OnStructuredChanged();
            };

            layout.Controls.Add(label, 0, row);
            layout.Controls.Add(slider, 1, row);
            layout.Controls.Add(numeric, 2, row);
            row++;
        }

        return layout;
    }

    private Control BuildRawPanel()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        _importLegacyButton = UiFactory.MakeSmallButton("从旧 ServerSettings.txt 导入");
        _importLegacyButton.Click += (_, _) => ImportLegacyServerSettings();
        _adoptRawButton = UiFactory.MakeSmallButton("解析并应用到表单");
        _adoptRawButton.Click += (_, _) => AdoptRawText();
        buttons.Controls.Add(_importLegacyButton);
        buttons.Controls.Add(_adoptRawButton);
        layout.Controls.Add(buttons, 0, 0);

        _rawUnknownLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 6),
            MaximumSize = new Size(1100, 0)
        };
        layout.Controls.Add(_rawUnknownLabel, 0, 1);

        _rawTextBox = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = UiTheme.MonoFont
        };
        _rawTextBox.TextChanged += (_, _) =>
        {
            if (_suppressChanges)
                return;
            _rawTextDirty = true;
            OnStructuredChanged();
            UpdateRawUnknownLabel();
        };
        layout.Controls.Add(_rawTextBox, 0, 2);
        return layout;
    }

    private void OnStructuredChanged()
    {
        if (_suppressChanges)
            return;
        SetDirty(true);
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        RefreshDirtyLabel();
    }

    private void RefreshDirtyLabel()
    {
        if (_dirtyLabel is null || _dirtyLabel.IsDisposed)
            return;
        _dirtyLabel.ForeColor = _dirty ? UiTheme.Warning : UiTheme.TextMuted;
        _dirtyLabel.Text = Loc.T(_dirty ? "有未保存的修改" : "没有未保存的修改");
    }

    private void RefreshControlsFromProfile(bool refreshRawText)
    {
        if (_boolChecks.Count == 0)
            return;

        _suppressChanges = true;
        try
        {
            foreach (var definition in ServerSettingsCatalog.All)
            {
                if (definition.Kind == ServerSettingValueKind.Boolean)
                {
                    if (_boolChecks.TryGetValue(definition.Key, out var check))
                        check.Checked = _profile.GetBoolean(definition);
                }
                else
                {
                    var percent = _profile.GetPercent(definition);
                    if (_ruleSliders.TryGetValue(definition.Key, out var slider))
                        slider.Value = percent;
                    if (_ruleNumerics.TryGetValue(definition.Key, out var numeric))
                        numeric.Value = percent;
                }
            }

            if (refreshRawText && _rawTextBox is not null)
            {
                // The native Win32 multiline edit needs CRLF to render line
                // breaks; the wire/file format stays LF.
                _rawTextBox.Text = _profile.FormatText().Replace("\n", Environment.NewLine);
                _rawTextDirty = false;
            }
        }
        finally
        {
            _suppressChanges = false;
        }

        UpdateRawUnknownLabel();
    }

    private ServerSettingsProfile ReadControlsIntoProfile()
    {
        var profile = _profile.Clone();
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (definition.Kind == ServerSettingValueKind.Boolean)
            {
                if (_boolChecks.TryGetValue(definition.Key, out var check))
                    profile.SetBoolean(definition, check.Checked);
            }
            else
            {
                if (_ruleNumerics.TryGetValue(definition.Key, out var numeric))
                    profile.SetPercent(definition, (int)Math.Round(numeric.Value));
            }
        }

        return profile;
    }

    private void ShowCategory(string key, bool force = false)
    {
        if (!force && string.Equals(_activeCategory, key, StringComparison.Ordinal))
            return;

        if (!string.Equals(_activeCategory, RawCategory, StringComparison.Ordinal))
        {
            _profile = ReadControlsIntoProfile();
        }
        else if (_rawTextDirty)
        {
            if (UiMessageBox.Show(View,
                    Loc.T("原始文本有未采用的修改。切换分类将丢弃这些修改。继续？"),
                    Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            _rawTextDirty = false;
        }

        if (string.Equals(key, RawCategory, StringComparison.Ordinal))
        {
            _suppressChanges = true;
            try
            {
                _rawTextBox.Text = _profile.FormatText().Replace("\n", Environment.NewLine);
                _rawTextDirty = false;
            }
            finally
            {
                _suppressChanges = false;
            }
            UpdateRawUnknownLabel();
        }

        _activeCategory = key;
        foreach (var pair in _categoryPanels)
            pair.Value.Visible = string.Equals(pair.Key, key, StringComparison.Ordinal);
        _contentHost.AutoScroll = !string.Equals(key, RawCategory, StringComparison.Ordinal);
        _contentHost.AutoScrollPosition = new Point(0, 0);

        foreach (var pair in _categoryButtons)
        {
            if (pair.Value is UiButton button)
            {
                button.Variant = string.Equals(pair.Key, key, StringComparison.Ordinal)
                    ? UiButtonVariant.Primary
                    : UiButtonVariant.Secondary;
                button.Invalidate();
            }
        }
    }

    private void SaveCurrentProfile()
    {
        SaveCurrentProfile(showStatus: true);
    }

    private bool SaveCurrentProfile(bool showStatus)
    {
        if (string.Equals(_activeCategory, RawCategory, StringComparison.Ordinal) && _rawTextDirty)
        {
            if (!AdoptRawText(markDirtyAfter: false))
                return false;
        }
        else if (!string.Equals(_activeCategory, RawCategory, StringComparison.Ordinal))
        {
            _profile = ReadControlsIntoProfile();
        }

        try
        {
            var saved = _profile.Clone();
            Host.SaveServerSettingsProfile(saved);
            _profile = Host.ServerSettingsProfile.Clone();
            _baseProfileSignature = Host.ServerSettingsProfile.FormatText();
            _rawTextDirty = false;
            SetDirty(false);
            RefreshRuntimeStatus();
            if (showStatus)
                SetStatus("{0:HH:mm:ss} 已保存规则到启动器配置。", UiTheme.Success, DateTime.Now);
            return true;
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not save server rules profile: " + ex.Message);
            SetStatus("保存服务器规则失败。", UiTheme.Error);
            if (showStatus)
            {
                UiMessageBox.Show(View, Loc.T("无法保存规则，请检查文件权限后重试。"),
                    Loc.T("保存失败"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return false;
        }
    }

    private async Task ApplyAsync()
    {
        UpdateApplyAvailability();
        if (!_applyButton.Enabled)
        {
            SetStatus("当前没有活动主机；请先创建或进入主机，再应用规则。", UiTheme.Warning);
            return;
        }

        if (UiMessageBox.Show(View,
                Loc.T("将保存规则并发送到当前主机。部分设置可能需要下一回合生效。继续？"),
                Loc.T("应用服务器规则"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!SaveCurrentProfile(showStatus: false))
            return;

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            var text = _profile.FormatText();
            await Host.SendRconAsync(RconCommands.ServerSettings(text), Host.Lifetime);
            Host.Log.Info($"Server rules sent ({ServerSettingsCatalog.All.Count} known settings, " +
                          $"{_profile.ExtraLines.Count} extra lines).");
            SetStatus("已发送服务器规则；请在运行时回读中确认，部分设置可能需下一回合生效。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Server rules send failed: " + ex.Message);
            SetStatus("发送服务器规则失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ReloadFromHost(bool confirmUnsaved)
    {
        if (confirmUnsaved && _dirty &&
            UiMessageBox.Show(View,
                Loc.T("当前修改尚未保存，继续重新载入将丢弃修改。是否继续？"),
                Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        _profile = Host.ServerSettingsProfile.Clone();
        _baseProfileSignature = Host.ServerSettingsProfile.FormatText();
        _rawTextDirty = false;
        RefreshControlsFromProfile(refreshRawText: true);
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        SetStatus("已重新载入启动器规则配置。", UiTheme.TextMuted);
    }

    private void RestoreDefaults()
    {
        if (UiMessageBox.Show(View,
                Loc.T("将把 41 项恢复为启动器默认值，并保留未知/自定义行。继续？"),
                Loc.T("恢复默认"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        var defaults = ServerSettingsProfile.CreateDefault();
        defaults.ExtraLines = new List<string>(_profile.ExtraLines);
        _profile = defaults;
        _rawTextDirty = false;
        RefreshControlsFromProfile(refreshRawText: true);
        SetDirty(true);
        SetStatus("已恢复默认值；尚未保存。", UiTheme.Warning);
    }

    private void ImportLegacyServerSettings()
    {
        if (UiMessageBox.Show(View,
                Loc.T("将从 TONGA 的 ServerSettings.txt 导入规则，不会修改该文件。继续？"),
                Loc.T("导入旧服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            var text = ServerSettingsStore.TryLoad(Host.Paths.ServerSettingsPath);
            if (text is null)
            {
                UiMessageBox.Show(View, Loc.T("未找到 TONGA 的 ServerSettings.txt。"),
                    Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var document = ServerSettingsDocument.Parse(text);
            var imported = _profile.Clone();
            imported.ApplyDocument(document);
            _profile = imported;
            _rawTextDirty = false;
            RefreshControlsFromProfile(refreshRawText: true);
            SetDirty(true);
            Host.Log.Info("Imported TONGA ServerSettings.txt into the launcher rules profile (not saved yet).");
            SetStatus("已导入旧服务器设置；请检查后保存。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not import TONGA ServerSettings.txt: " + ex.Message);
            SetStatus("导入旧服务器设置失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("导入失败，请检查文件后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool AdoptRawText(bool markDirtyAfter = true)
    {
        try
        {
            var document = ServerSettingsDocument.Parse(_rawTextBox.Text);
            var updated = _profile.Clone();
            updated.ApplyDocument(document);
            _profile = updated;
            _rawTextDirty = false;
            RefreshControlsFromProfile(refreshRawText: true);
            if (markDirtyAfter)
            {
                SetDirty(true);
                SetStatus("已解析原始文本并更新表单；尚未保存。", UiTheme.TextMuted);
            }
            return true;
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not parse raw server settings: " + ex.Message);
            SetStatus("解析原始文本失败。", UiTheme.Error);
            if (markDirtyAfter)
            {
                UiMessageBox.Show(View, Loc.T("无法解析原始文本。"),
                    Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return false;
        }
    }

    private void AdoptRawText()
    {
        AdoptRawText(markDirtyAfter: true);
    }

    private void UpdateRawUnknownLabel()
    {
        if (_rawUnknownLabel is null || _rawUnknownLabel.IsDisposed)
            return;

        var count = _rawTextDirty
            ? ServerSettingsDocument.Parse(_rawTextBox.Text).ExtraLines.Count
            : _profile.UnknownLineCount;
        _rawUnknownLabel.Text = Loc.F("未知/自定义行: {0}（保存和发送时会保留）", count);
    }

    private void RefreshRuntimeStatus()
    {
        if (_runtimeLabel is null || _runtimeLabel.IsDisposed)
            return;

        var snapshot = Host.RuntimeSettings;
        if (snapshot is null || !snapshot.HasValues)
        {
            _runtimeLabel.Text = Loc.T("运行时当前设置: 尚未读取");
            return;
        }

        var available = 0;
        var differences = 0;
        var differenceLabels = new List<string>();
        var saved = Host.ServerSettingsProfile;
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (!snapshot.TryGetRaw(definition, out var runtimeRaw))
                continue;
            available++;
            if (string.Equals(runtimeRaw, saved.GetRaw(definition), StringComparison.Ordinal))
                continue;
            differences++;
            differenceLabels.Add(Loc.T(definition.Label));
        }

        if (differences == 0)
        {
            _runtimeLabel.Text = Loc.F(
                "运行时当前设置: {0} 项可用，与本地已保存值一致（{1:HH:mm:ss}）",
                available,
                snapshot.CapturedAt.LocalDateTime);
            return;
        }

        var preview = string.Join(Loc.T("、"), differenceLabels.Take(4));
        if (differenceLabels.Count > 4)
            preview += " " + Loc.F("等 {0} 项", differenceLabels.Count - 4);
        _runtimeLabel.Text = Loc.F(
            "运行时当前设置: {0} 项可用，{1} 项与本地已保存值不同: {2}（{3:HH:mm:ss}）",
            available,
            differences,
            preview,
            snapshot.CapturedAt.LocalDateTime);
    }

    private void UpdateApplyAvailability()
    {
        if (_applyButton is null || _applyButton.IsDisposed)
            return;

        var hasHost = Host.RoomSession.Current is not null || Host.LanSession.Current is not null;
        _applyButton.Enabled = hasHost && Host.IsRconAuthenticated;
        _applyHintLabel.ForeColor = hasHost ? UiTheme.TextMuted : UiTheme.Warning;
        _applyHintLabel.Text = hasHost
            ? Loc.T("已检测到活动主机：应用会保存规则并发送到运行时。")
            : Loc.T("当前没有活动主机：可以保存规则，创建或进入主机后再应用。");
        _toolTip.SetToolTip(_applyButton, _applyHintLabel.Text);
        if (_rawUnknownLabel is not null)
            UpdateRawUnknownLabel();
    }

    private void ApplyTooltips()
    {
        foreach (var pair in _boolChecks)
        {
            if (ServerSettingsCatalog.ByKey.TryGetValue(pair.Key, out var definition))
                _toolTip.SetToolTip(pair.Value, BuildSettingTooltip(definition));
        }

        foreach (var pair in _ruleSliders)
        {
            if (ServerSettingsCatalog.ByKey.TryGetValue(pair.Key, out var definition))
            {
                var tip = BuildSettingTooltip(definition);
                _toolTip.SetToolTip(pair.Value, tip);
                if (_ruleNumerics.TryGetValue(pair.Key, out var numeric))
                    _toolTip.SetToolTip(numeric, tip);
                if (_ruleLabels.TryGetValue(pair.Key, out var label))
                    _toolTip.SetToolTip(label, tip);
            }
        }
    }

    private static string BuildSettingTooltip(ServerSettingDefinition definition)
    {
        var lines = new List<string>
        {
            definition.Key,
            Loc.F("运行时字段: {0}", definition.RuntimeKey)
        };
        if (definition.IsInverted)
            lines.Add(Loc.T("界面值相对于原始键取反。"));
        if (definition.PolarityUnverified)
            lines.Add(Loc.T("极性尚未在真实 BFV 中验证。"));
        if (definition.IsExperimental)
            lines.Add(Loc.T("实验性设置，BFV 中效果待验证。"));
        return string.Join(Environment.NewLine, lines);
    }

    private void SetStatus(string source, Color color, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusColor = color;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;
        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.ForeColor = _statusColor;
    }
}
