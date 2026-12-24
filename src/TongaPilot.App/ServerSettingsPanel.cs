using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class ServerSettingsPanel : UserControl
{
    private readonly ILauncherHost _host;
    private readonly bool _compact;
    private readonly ToolTip _toolTip = new() { ShowAlways = true };
    private readonly System.Windows.Forms.Timer _runtimeTimer = new() { Interval = 1000 };
    private readonly Dictionary<string, UiCheckBox> _boolChecks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<UiCheckBox>> _sharedRawKeyChecks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiSnapSlider> _ruleSliders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiNumericUpDown> _ruleNumerics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _ruleLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<ServerSettingGroup, Button> _categoryButtons = new();
    private readonly Dictionary<ServerSettingGroup, Control> _categoryPanels = new();
    private readonly Dictionary<ServerSettingGroup, Label> _groupHeadings = new();

    private ServerSettingsProfile _profile;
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
    private ServerSettingGroup? _activeCategory;
    private string _statusSource = "尚未载入服务器规则。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private bool _dirty;
    private bool _suppressChanges;
    private DateTimeOffset _lastApplyAt = DateTimeOffset.MinValue;
    private string _baseProfileSignature = string.Empty;

    public ServerSettingsPanel(ILauncherHost host, bool compact)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _compact = compact;
        _profile = _host.ServerSettingsProfile.Clone();
        _baseProfileSignature = _host.ServerSettingsProfile.FormatText();

        Dock = DockStyle.Fill;
        BackColor = Color.Transparent;
        Margin = new Padding(0);
        AutoScaleMode = AutoScaleMode.Inherit;

        BuildUi();
        RefreshLanguage();
        RefreshControlsFromProfile();
        ShowCategory(ServerSettingsCatalog.Groups[0].Group, force: true);
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        SetStatus("已载入启动器规则配置。", UiTheme.TextMuted);

        _runtimeTimer.Tick += (_, _) => RefreshRuntimeStatus();
    }

    public void OnActivated()
    {
        var sharedSignature = _host.ServerSettingsProfile.FormatText();
        if (!_dirty)
        {
            // Entering the page with an unchanged shared profile used to
            // clone and rewrite every official control on every activation.
            if (!string.Equals(sharedSignature, _baseProfileSignature, StringComparison.Ordinal))
                ReloadFromHost(sharedSignature, "已载入启动器规则配置。");
        }
        else if (!string.Equals(sharedSignature, _baseProfileSignature, StringComparison.Ordinal) &&
                 UiMessageBox.Show(this,
                     Loc.T("规则配置已在其他页面更新。当前有未保存修改，是否重新载入并丢弃这些修改？"),
                     Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            ReloadFromHost(sharedSignature, "已重新载入启动器规则配置。");
        }

        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        _runtimeTimer.Start();
    }

    private void ReloadFromHost(string sharedSignature, string statusSource)
    {
        _profile = _host.ServerSettingsProfile.Clone();
        _baseProfileSignature = sharedSignature;
        RefreshControlsFromProfile();
        SetDirty(false);
        SetStatus(statusSource, UiTheme.TextMuted);
    }

    public void OnDeactivated()
    {
        _runtimeTimer.Stop();
    }

    public void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            _runtimeTimer.Stop();
        UpdateApplyAvailability();
    }

    public void BindFromSettings()
    {
        if (_dirty)
            return;
        _profile = _host.ServerSettingsProfile.Clone();
        _baseProfileSignature = _host.ServerSettingsProfile.FormatText();
        RefreshControlsFromProfile();
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
    }

    public void RefreshLanguage()
    {
        _titleLabel.Text = Loc.T("服务器设置");
        _pathLabel.Text = Loc.F("启动器规则配置: {0}", _host.Paths.ServerSettingsProfilePath);
        _pathLabel.Visible = !_compact;
        _saveButton.Text = Loc.T("保存规则");
        _applyButton.Text = Loc.T("应用到主机");
        _reloadButton.Text = Loc.T("重新载入");
        _defaultsButton.Text = Loc.T("恢复默认");

        foreach (var group in ServerSettingsCatalog.Groups)
        {
            if (_categoryButtons.TryGetValue(group.Group, out var button))
                button.Text = Loc.T(group.Label);
        }

        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (_boolChecks.TryGetValue(definition.Key, out var check))
                check.Text = Loc.T(definition.Label);
            if (_ruleLabels.TryGetValue(definition.Key, out var label))
                label.Text = Loc.T(definition.Label);
        }

        foreach (var group in ServerSettingsCatalog.Groups)
        {
            if (_groupHeadings.TryGetValue(group.Group, out var heading))
                heading.Text = Loc.T(group.Label);
        }

        RefreshDirtyLabel();
        RefreshStatus();
        RefreshRuntimeStatus();
        UpdateApplyAvailability();
        ApplyTooltips();
    }

    public bool ConfirmClose()
    {
        if (!_dirty)
            return true;

        var result = UiMessageBox.Show(_host.UiRoot,
            Loc.T("服务器规则有未保存的修改。是否保存后退出？选择“否”将丢弃修改。"),
            Loc.T("服务器设置"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (result == DialogResult.Cancel)
            return false;
        if (result == DialogResult.No)
            return true;
        return SaveCurrentProfile(showStatus: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _runtimeTimer.Stop();
            _runtimeTimer.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BuildUi()
    {
        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 6, 0, 0),
            MaximumSize = new Size(1100, 0)
        };

        if (_compact)
        {
            var compactRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Color.Transparent,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            compactRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            compactRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            compactRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            compactRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            compactRoot.Controls.Add(BuildHeader(), 0, 0);
            compactRoot.Controls.Add(BuildCompactCategoryBar(), 0, 1);
            compactRoot.Controls.Add(BuildContentHost(), 0, 2);
            compactRoot.Controls.Add(_statusLabel, 0, 3);
            Controls.Add(compactRoot);
            return;
        }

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

        var header = BuildHeader();
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);
        root.Controls.Add(BuildCategoryRail(), 0, 1);
        root.Controls.Add(BuildContentHost(), 1, 1);
        root.Controls.Add(_statusLabel, 0, 2);
        root.SetColumnSpan(_statusLabel, 2);

        Controls.Add(root);
    }

    private Control BuildCompactCategoryBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4),
            Padding = new Padding(0)
        };
        bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var buttons = new FlowLayoutPanel
        {
            Name = "CategoryButtons",
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        foreach (var group in ServerSettingsCatalog.Groups)
        {
            var button = CreateCategoryButton(group.Group);
            button.Width = 78;
            button.Height = 32;
            button.Margin = new Padding(0, 0, 4, 4);
            buttons.Controls.Add(button);
        }

        _dirtyLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        bar.Controls.Add(buttons, 0, 0);
        bar.Controls.Add(_dirtyLabel, 0, 1);
        return bar;
    }

    private Button CreateCategoryButton(ServerSettingGroup group)
    {
        var label = ServerSettingsCatalog.Groups.First(info => info.Group == group).Label;
        var button = UiFactory.MakeSmallButton(label);
        button.Click += (_, _) => ShowCategory(group);
        _categoryButtons[group] = button;
        return button;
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
        foreach (var group in ServerSettingsCatalog.Groups)
        {
            var button = CreateCategoryButton(group.Group);
            button.Width = 160;
            button.Height = 36;
            button.Margin = new Padding(0, 0, 0, 6);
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

        foreach (var groupInfo in ServerSettingsCatalog.Groups)
        {
            var group = groupInfo.Group;
            _categoryPanels[group] = group == ServerSettingGroup.Rules
                ? BuildRulesPanel(group)
                : BuildBooleanPanel(group);
            _contentHost.Controls.Add(_categoryPanels[group]);
        }

        foreach (var panel in _categoryPanels.Values)
            panel.Visible = false;

        BuildSharedRawKeyChecks();
        return _contentHost;
    }

    private Control BuildBooleanPanel(ServerSettingGroup group)
    {
        const int columns = 2;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = columns,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        for (var column = 0; column < columns; column++)
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));

        var heading = CreateSectionHeading();
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, columns);
        _groupHeadings[group] = heading;

        AddBooleanChecks(layout, ServerSettingsCatalog.PanelInGroup(group).ToArray(), 1, columns);
        return layout;
    }

    private static Label CreateSectionHeading() => new()
    {
        AutoSize = true,
        ForeColor = UiTheme.TextSecondary,
        BackColor = Color.Transparent,
        Font = UiTheme.SectionFont,
        Margin = new Padding(4, 0, 0, 8)
    };

    private void BuildSharedRawKeyChecks()
    {
        foreach (var group in ServerSettingsCatalog.RawKeyGroups.Values)
        {
            if (group.Count < 2)
                continue;

            var controls = new List<UiCheckBox>();
            foreach (var definition in group)
            {
                if (_boolChecks.TryGetValue(definition.Key, out var check))
                    controls.Add(check);
            }

            if (controls.Count > 1 && group[0].RawKey is { } rawKey)
                _sharedRawKeyChecks[rawKey] = controls;
        }
    }

    private void OnBooleanChanged(ServerSettingDefinition definition, UiCheckBox check)
    {
        if (_suppressChanges)
            return;

        if (definition.RawKey is { } rawKey &&
            _sharedRawKeyChecks.TryGetValue(rawKey, out var controls))
        {
            _suppressChanges = true;
            try
            {
                foreach (var other in controls)
                {
                    if (!ReferenceEquals(other, check))
                        other.Checked = check.Checked;
                }
            }
            finally
            {
                _suppressChanges = false;
            }
        }

        OnStructuredChanged();
    }

    private int AddBooleanChecks(
        TableLayoutPanel layout,
        IReadOnlyList<ServerSettingDefinition> definitions,
        int startRow,
        int columns)
    {
        for (var index = 0; index < definitions.Count; index++)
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
            if (definition.IsSupported)
            {
                check.CheckedChanged += (_, _) => OnBooleanChanged(definition, check);
            }
            else
            {
                check.Enabled = false;
                check.TabStop = false;
                check.Checked = false;
            }

            _boolChecks[definition.Key] = check;
            layout.Controls.Add(check, index % columns, startRow + index / columns);
        }

        return startRow + (definitions.Count + columns - 1) / columns;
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
        _groupHeadings[group] = heading;

        var row = 1;
        foreach (var definition in ServerSettingsCatalog.OfficialInGroup(group))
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
                definition.MaxPercent,
                10,
                " %",
                unlimitedAtZero: definition.Key == ServerSettingsCatalog.TicketCountScaleKey);
            _ruleSliders[definition.Key] = slider;

            var numeric = UiFactory.MakeNumeric(0, definition.MaxPercent);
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
        _dirtyLabel.Visible = _dirty;
        if (!_dirty)
        {
            _dirtyLabel.Text = string.Empty;
            return;
        }

        _dirtyLabel.ForeColor = UiTheme.Warning;
        _dirtyLabel.Text = Loc.T("有未保存的修改");
    }

    private void RefreshControlsFromProfile()
    {
        if (_boolChecks.Count == 0)
            return;

        _suppressChanges = true;
        try
        {
            foreach (var definition in ServerSettingsCatalog.Supported)
            {
                if (definition.Kind == ServerSettingValueKind.Boolean)
                {
                    if (_boolChecks.TryGetValue(definition.Key, out var check))
                    {
                        var wanted = _profile.GetBoolean(definition);
                        if (check.Checked != wanted)
                            check.Checked = wanted;
                    }
                }
                else
                {
                    var percent = _profile.GetPercent(definition);
                    if (_ruleSliders.TryGetValue(definition.Key, out var slider) && slider.Value != percent)
                        slider.Value = percent;
                    if (_ruleNumerics.TryGetValue(definition.Key, out var numeric) && numeric.Value != percent)
                        numeric.Value = percent;
                }
            }
        }
        finally
        {
            _suppressChanges = false;
        }
    }

    private ServerSettingsProfile ReadControlsIntoProfile()
    {
        var profile = _profile.Clone();
        foreach (var definition in ServerSettingsCatalog.Supported)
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

    private void ShowCategory(ServerSettingGroup group, bool force = false)
    {
        if (!force && _activeCategory == group)
            return;

        if (_activeCategory is not null)
            _profile = ReadControlsIntoProfile();

        _activeCategory = group;
        foreach (var pair in _categoryPanels)
            pair.Value.Visible = pair.Key == group;
        _contentHost.AutoScroll = true;
        _contentHost.AutoScrollPosition = new Point(0, 0);

        foreach (var pair in _categoryButtons)
        {
            if (pair.Value is UiButton button)
            {
                button.Variant = pair.Key == group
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
        _profile = ReadControlsIntoProfile();

        try
        {
            var saved = _profile.Clone();
            _host.SaveServerSettingsProfile(saved);
            _profile = _host.ServerSettingsProfile.Clone();
            _baseProfileSignature = _host.ServerSettingsProfile.FormatText();
            SetDirty(false);
            RefreshRuntimeStatus();
            if (showStatus)
                SetStatus("{0:HH:mm:ss} 已保存规则到启动器配置。", UiTheme.Success, DateTime.Now);
            return true;
        }
        catch (Exception ex)
        {
            _host.Log.Error("Could not save server rules profile: " + ex.Message);
            SetStatus("保存服务器规则失败。", UiTheme.Error);
            if (showStatus)
            {
                UiMessageBox.Show(this, Loc.T("无法保存规则，请检查文件权限后重试。"),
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

        if (UiMessageBox.Show(this,
                Loc.T("将保存规则并发送到当前主机。部分设置可能需要下一回合生效。继续？"),
                Loc.T("应用服务器规则"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!SaveCurrentProfile(showStatus: false))
            return;

        if (!await _host.EnsureRuntimeAsync())
            return;

        try
        {
            var text = _profile.FormatRuntimeText();
            _lastApplyAt = DateTimeOffset.Now;
            await _host.SendRconAsync(RconCommands.ServerSettings(text), _host.Lifetime);
            _host.Log.Info($"Server rules sent ({ServerSettingsCatalog.Supported.Count} known settings, " +
                          $"{_profile.ExtraLines.Count} extra lines).");
            SetStatus("已发送服务器规则；请在运行时回读中确认，部分设置可能需下一回合生效。", UiTheme.Success);
            RefreshRuntimeStatus();
        }
        catch (Exception ex)
        {
            _host.Log.Error("Server rules send failed: " + ex.Message);
            SetStatus("发送服务器规则失败。", UiTheme.Error);
            UiMessageBox.Show(this, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal async Task<bool> ApplyForHostStartAsync(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var rules = HostSettingsRuleSync.PrepareForHost(host, ReadControlsIntoProfile());
        try
        {
            _host.SaveServerSettingsProfile(rules);
        }
        catch (Exception ex)
        {
            _host.Log.Error("Could not save server rules profile: " + ex.Message);
            SetStatus("保存服务器规则失败。", UiTheme.Error);
            return false;
        }

        _profile = _host.ServerSettingsProfile.Clone();
        _baseProfileSignature = _host.ServerSettingsProfile.FormatText();
        RefreshControlsFromProfile();
        SetDirty(false);
        RefreshRuntimeStatus();

        try
        {
            var text = _profile.FormatRuntimeText();
            _lastApplyAt = DateTimeOffset.Now;
            await _host.SendRconAsync(RconCommands.ServerSettings(text), _host.Lifetime);
            _host.Log.Info($"Server rules sent at host start ({ServerSettingsCatalog.Supported.Count} known settings, " +
                          $"{_profile.ExtraLines.Count} extra lines).");
            SetStatus("已发送服务器规则；请在运行时回读中确认，部分设置可能需下一回合生效。", UiTheme.Success);
            return true;
        }
        catch (Exception ex)
        {
            _host.Log.Error("Server rules send failed at host start: " + ex.Message);
            SetStatus("发送服务器规则失败。", UiTheme.Error);
            return false;
        }
    }

    private void ReloadFromHost(bool confirmUnsaved)
    {
        if (confirmUnsaved && _dirty &&
            UiMessageBox.Show(this,
                Loc.T("当前修改尚未保存，继续重新载入将丢弃修改。是否继续？"),
                Loc.T("服务器设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        _profile = _host.ServerSettingsProfile.Clone();
        _baseProfileSignature = _host.ServerSettingsProfile.FormatText();
        RefreshControlsFromProfile();
        SetDirty(false);
        UpdateApplyAvailability();
        RefreshRuntimeStatus();
        SetStatus("已重新载入启动器规则配置。", UiTheme.TextMuted);
    }

    private void RestoreDefaults()
    {
        if (UiMessageBox.Show(this,
                Loc.F("将把 {0} 项恢复为启动器默认值，并保留未知/自定义行。继续？",
                    ServerSettingsCatalog.Supported.Count),
                Loc.T("恢复默认"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        var defaults = ServerSettingsProfile.CreateDefault();
        defaults.ExtraLines = new List<string>(_profile.ExtraLines);
        _profile = defaults;
        RefreshControlsFromProfile();
        SetDirty(true);
        SetStatus("已恢复默认值；尚未保存。", UiTheme.Warning);
    }

    private void RefreshRuntimeStatus()
    {
        if (_runtimeLabel is null || _runtimeLabel.IsDisposed)
            return;

        var snapshot = _host.RuntimeSettings;
        if (snapshot is null || !snapshot.HasValues)
        {
            _runtimeLabel.Text = Loc.T("运行时当前设置: 尚未读取") + ConsoleFeedbackSuffix();
            return;
        }

        var available = 0;
        var differences = 0;
        var differenceLabels = new List<string>();
        var saved = _host.ServerSettingsProfile;
        foreach (var definition in ServerSettingsCatalog.Supported.Where(definition => definition.IsOfficial))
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
                snapshot.CapturedAt.LocalDateTime) + ConsoleFeedbackSuffix();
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
            snapshot.CapturedAt.LocalDateTime) + ConsoleFeedbackSuffix();
    }

    private string ConsoleFeedbackSuffix()
    {
        var feedback = _host.RuntimeConsoleFeedback;
        if (feedback is null || feedback.CapturedAt < _lastApplyAt)
            return string.Empty;

        var value = string.IsNullOrWhiteSpace(feedback.Value)
            ? Loc.T("（无内容）")
            : feedback.Value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (value.Length > 200)
            value = value[..200] + "…";

        return Loc.F(feedback.IsError ? "；运行时错误: {0}" : "；运行时返回: {0}", value);
    }

    private void UpdateApplyAvailability()
    {
        if (_applyButton is null || _applyButton.IsDisposed)
            return;

        var hasHost = _host.RoomSession.Current is not null || _host.LanSession.Current is not null;
        _applyButton.Enabled = hasHost && _host.IsRconAuthenticated;
        _applyHintLabel.Visible = !_compact || hasHost;
        _applyHintLabel.ForeColor = hasHost ? UiTheme.TextMuted : UiTheme.Warning;
        _applyHintLabel.Text = hasHost
            ? Loc.T("已检测到活动主机：应用会保存规则并发送到运行时。")
            : Loc.T("当前没有活动主机：可以保存规则，创建或进入主机后再应用。");
        _toolTip.SetToolTip(_applyButton, _applyHintLabel.Visible ? _applyHintLabel.Text : string.Empty);
    }

    private void ApplyTooltips()
    {
        foreach (var pair in _boolChecks)
        {
            if (ServerSettingsCatalog.ById.TryGetValue(pair.Key, out var definition))
                _toolTip.SetToolTip(pair.Value, BuildSettingTooltip(definition));
        }

        foreach (var pair in _ruleSliders)
        {
            if (ServerSettingsCatalog.ById.TryGetValue(pair.Key, out var definition))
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
        var lines = new List<string>();
        if (definition.IsSupported)
        {
            lines.Add(definition.Key);
            if (definition.RawKey is { } rawKey && !string.Equals(rawKey, definition.Key, StringComparison.Ordinal))
                lines.Add(Loc.F("原始键: {0}", rawKey));
            if (definition.RuntimeKey is { } runtimeKey)
                lines.Add(Loc.F("运行时字段: {0}", runtimeKey));
            else if (definition.RawKey is not null)
                lines.Add(Loc.T("仅通过原始键发送，暂无运行时结构化回读。"));
        }
        else
        {
            lines.Add(Loc.T("当前 Tonga.dll 尚未提供此设置字段；控件保留但暂不可用。"));
        }

        if (definition.IsMappingUnverified)
            lines.Add(Loc.T("字段映射、极性或运行时回读尚未在真实 BFV 中验证。"));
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
        if (string.Equals(_statusSource, source, StringComparison.Ordinal) &&
            _statusColor == color &&
            _statusArgs.SequenceEqual(args))
        {
            return;
        }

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
