using System;
using System.Drawing;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Builds and reads the shared room settings rows used by both the online
/// setup page and the LAN setup page. It writes directly into the caller's
/// two-column table so both pages keep the same field validation and content.
/// </summary>
internal sealed class HostSettingsEditor
{
    private readonly TableLayoutPanel _layout;
    private readonly UiTextBox _serverNameBox;
    private readonly UiTextBox _passwordBox;
    private readonly ModeMapSelector _selection = new();
    private readonly UiNumericUpDown _maxPlayers;
    private readonly UiSnapSlider _ticketCount;
    private readonly UiSnapSlider _roundTime;
    private readonly ComboBox _tickRate;
    private readonly CheckBox _disablePreRound;
    private readonly CheckBox _spectator;
    private readonly CheckBox _useProxy;
    private readonly Label _mapHint;
    private readonly Label _modeHint;
    private decimal _maxPlayersBeforeFirestorm;
    private bool _firestormSettingsApplied;
    private int _row;

    public HostSettingsEditor(TableLayoutPanel layout, int startRow)
    {
        _layout = layout;
        _row = startRow;

        _serverNameBox = new UiTextBox { Dock = DockStyle.Fill };
        AddRow("服务器名称", _serverNameBox);

        _passwordBox = new UiTextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
        AddRow("加入密码（可留空）", _passwordBox);

        AddRow("游戏模式", _selection.ModeControl);

        _modeHint = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 6)
        };
        _layout.Controls.Add(_modeHint, 0, _row);
        _layout.SetColumnSpan(_modeHint, 2);
        _row++;

        _selection.MapControl.SelectedIndexChanged += (_, _) => UpdateMapHint();
        AddRow("地图", _selection.MapControl);

        _mapHint = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 6)
        };
        _layout.Controls.Add(_mapHint, 0, _row);
        _layout.SetColumnSpan(_mapHint, 2);
        _row++;

        _maxPlayers = MakeNumeric(1, 256);
        AddRow("最大玩家数", _maxPlayers);

        _ticketCount = new UiSnapSlider(0, 300, 10, " %", unlimitedAtZero: true);
        AddRow("兵力值 (TicketCountScale)", _ticketCount);

        _roundTime = new UiSnapSlider(0, 500, 10, " %");
        AddRow("回合时间", _roundTime);

        _tickRate = new HudComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        foreach (var rate in ServerRefreshRate.HostRefreshRates)
            _tickRate.Items.Add(new RefreshRateChoiceItem(rate));
        SelectTickRateValue(LauncherRoomProfile.DefaultTickRate);
        AddRow("刷新率", _tickRate);

        var flags = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent
        };
        _disablePreRound = new UiCheckBox { Text = "禁用准备阶段", AutoSize = true };
        _spectator = new UiCheckBox { Text = "主持者观战", AutoSize = true };
        _useProxy = new UiCheckBox { Text = "使用代理 (UseProxy)", AutoSize = true };
        flags.Controls.Add(_disablePreRound);
        flags.Controls.Add(_spectator);
        flags.Controls.Add(_useProxy);
        AddRow("模式标志", flags);

        _selection.ModeChanged += UpdateModeHint;
        _selection.ModeChanged += ApplyFirestormSettings;
        _selection.Select("Conquest0", null);
    }

    public int NextRow => _row;

    public string MapText => _selection.Map;
    public string ModeText => _selection.Mode;

    public void SelectModeAndMap(string mode, string map) => _selection.Select(mode, map);

    public bool UseProxyChecked => _useProxy.Checked;

    public void ClearSelection() => _selection.ClearSelection();

    /// <summary>
    /// Re-applies the selected internal values so a fixed-list ComboBox
    /// redraws the localized display text after a language switch that
    /// happened while the owning page was hidden.
    /// </summary>
    public void RefreshSelectedValues()
    {
        var map = MapText;
        var mode = ModeText;
        var tickRate = SelectedTickRate;
        SelectModeAndMap(mode, map);
        SelectTickRateValue(tickRate);
    }

    private int SelectedTickRate =>
        _tickRate.SelectedItem is RefreshRateChoiceItem item
            ? item.Value
            : LauncherRoomProfile.DefaultTickRate;

    private void SelectTickRateValue(int value)
    {
        var normalized = ServerRefreshRate.NormalizeHostRefreshRate(value);
        for (var i = 0; i < _tickRate.Items.Count; i++)
        {
            if (_tickRate.Items[i] is RefreshRateChoiceItem item && item.Value == normalized)
            {
                _tickRate.SelectedIndex = i;
                return;
            }
        }
    }

    public void SetDisablePreRound(bool value) => _disablePreRound.Checked = value;

    public void SetUseProxyVisible(bool visible)
    {
        _useProxy.Visible = visible;
    }

    public void Bind(HostSettings host, bool useProxy, string preferredLevel, string preferredMode)
    {
        _firestormSettingsApplied = false;
        _maxPlayers.Enabled = true;
        _serverNameBox.Text = host.ServerName;
        _passwordBox.Text = host.ServerPassword;
        _maxPlayers.Value = ClampNumeric(_maxPlayers, host.MaxPlayers);
        _ticketCount.Value = host.TicketCountScale;
        _roundTime.Value = host.RoundTimeLimit;
        SelectTickRateValue(host.TickRate);
        _disablePreRound.Checked = host.DisablePreRound;
        _spectator.Checked = host.IsSpectator;
        _useProxy.Checked = useProxy;

        SelectModeAndMap(!string.IsNullOrWhiteSpace(host.Mode) ? host.Mode : preferredMode, preferredLevel);
        ClearSelection();
    }

    public HostSettings Read(out string? validationError)
    {
        validationError = null;
        var settings = new HostSettings
        {
            ServerName = _serverNameBox.Text.Trim(),
            ServerPassword = _passwordBox.Text,
            Level = MapText,
            Mode = ModeText,
            MaxPlayers = IsFirestormMode(ModeText) ? 60 : (int)_maxPlayers.Value,
            TicketCountScale = _ticketCount.Value,
            RoundTimeLimit = _roundTime.Value,
            TickRate = SelectedTickRate,
            DisablePreRound = _disablePreRound.Checked,
            IsSpectator = _spectator.Checked,
            UseProxy = _useProxy.Checked
        };

        if (string.IsNullOrWhiteSpace(settings.ServerName))
            validationError = Loc.T("请输入服务器名称。");
        else if (string.IsNullOrWhiteSpace(settings.Level))
            validationError = Loc.T("请选择地图。");
        else if (string.IsNullOrWhiteSpace(settings.Mode))
            validationError = Loc.T("请选择游戏模式。");
        else if (!BattlefieldModeCatalog.IsCompatible(settings.Level, settings.Mode))
            validationError = Loc.T("所选地图不支持当前游戏模式。");

        return settings;
    }

    private void ApplyFirestormSettings()
    {
        if (IsFirestormMode(ModeText))
        {
            if (!_firestormSettingsApplied)
            {
                _maxPlayersBeforeFirestorm = _maxPlayers.Value;
                _firestormSettingsApplied = true;
            }

            _maxPlayers.Value = 60;
            _maxPlayers.Enabled = false;
            return;
        }

        if (_firestormSettingsApplied)
        {
            _maxPlayers.Value = ClampNumeric(_maxPlayers, _maxPlayersBeforeFirestorm);
            _firestormSettingsApplied = false;
        }

        _maxPlayers.Enabled = true;
    }

    private static bool IsFirestormMode(string? mode) =>
        string.Equals(mode?.Trim(), "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode?.Trim(), "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode?.Trim(), "DakarSolo0", StringComparison.OrdinalIgnoreCase);

    public void UpdateMapHint()
    {
        if (_mapHint is null)
            return;

        var value = MapText;
        _mapHint.Tag = null;
        _mapHint.Text = string.IsNullOrEmpty(value)
            ? Loc.T("地图路径示例：Levels/MP/MP_Rotterdam/MP_Rotterdam")
            : Loc.F("显示名: {0}  |  将发送: {1}", MapCatalog.DisplayName(value), value);
    }

    public void UpdateModeHint()
    {
        if (_modeHint is null)
            return;

        var value = ModeText;
        _modeHint.Tag = null;
        _modeHint.Text = string.IsNullOrEmpty(value)
            ? Loc.T("游戏模式示例：Conquest0")
            : Loc.F("显示名: {0}  |  将发送: {1}", MapCatalog.ModeDisplayName(value), value);
    }

    private void AddRow(string labelText, Control control)
    {
        _layout.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 10, 0)
        }, 0, _row);
        if (control is TextBoxBase or ComboBox or UiTextBox)
            UiTheme.CenterRowControl(control, stretchWidth: true);
        _layout.Controls.Add(control, 1, _row);
        _row++;
    }

    private static UiNumericUpDown MakeNumeric(decimal minimum, decimal maximum)
    {
        return new UiNumericUpDown
        {
            Minimum = minimum,
            Maximum = maximum,
            Size = new Size(120, UiTheme.InputHeight),
            MinimumSize = new Size(120, UiTheme.InputHeight),
            Value = minimum,
            Anchor = AnchorStyles.Left,
            ThousandsSeparator = false
        };
    }

    private static decimal ClampNumeric(UiNumericUpDown control, decimal value)
    {
        return Math.Min(control.Maximum, Math.Max(control.Minimum, value));
    }
}

internal sealed class RefreshRateChoiceItem
{
    public RefreshRateChoiceItem(int value) => Value = value;

    public int Value { get; }

    public override string ToString() => Loc.F("{0} Hz", Value);
}
