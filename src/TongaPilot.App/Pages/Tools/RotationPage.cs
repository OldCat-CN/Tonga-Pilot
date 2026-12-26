using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class RotationPage : AppPage
{
    private ComboBox _mapBox = null!;
    private ComboBox _modeBox = null!;
    private UiNumericUpDown _roundsBox = null!;
    private UiTextBox _textBox = null!;
    private Button _sendButton = null!;
    private Label _statusLabel = null!;
    private RotationPreviewControl _preview = null!;
    private Panel _previewScroll = null!;
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 180 };
    private string _statusSource = "尚未发送地图轮换。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private bool _languageDirty;
    private bool _updatingMapChoices;
    private string? _previewKey;

    public RotationPage(ILauncherHost host)
        : base(PageIds.Rotation, "地图轮换", host)
    {
        View.AutoScroll = false;
        BuildUi();
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            RefreshPreview();
        };
        Host.MapOptions.MapSuggested += OnMapSuggested;
        Host.MapOptions.ModeSuggested += OnModeSuggested;
        RefreshPreview();
    }

    public override void OnActivated()
    {
        if (_languageDirty)
        {
            // Only the hidden-language case needs the fixed-list combos to be
            // re-selected; normal page switches keep their selected items.
            _languageDirty = false;
            UiFactory.ClearComboBoxSelection(_mapBox);
            UiFactory.ClearComboBoxSelection(_modeBox);
            UiFactory.DeferClearSelection(_mapBox);
            UiFactory.DeferClearSelection(_modeBox);
            MapCatalog.SelectModeValue(_modeBox, MapCatalog.ReadModeValue(_modeBox));
            SelectCompatibleMapValue(MapCatalog.ReadMapValue(_mapBox));
        }

        RefreshPreview();
    }

    public override void OnDeactivated()
    {
        _previewTimer.Stop();
    }

    public override object? CaptureLanguageState() =>
        new MapModeSelection(MapCatalog.ReadMapValue(_mapBox), MapCatalog.ReadModeValue(_modeBox));

    public override void RestoreLanguageState(object? state)
    {
        if (state is not MapModeSelection selection)
            return;
        _languageDirty = false;
        MapCatalog.SelectModeValue(_modeBox, selection.Mode);
        SelectCompatibleMapValue(selection.Map);
    }

    public override void RefreshLanguage()
    {
        if (!View.Visible)
            _languageDirty = true;
        RefreshStatus();
        _preview.RefreshLanguage();
    }

    public override void Dispose()
    {
        Host.MapOptions.MapSuggested -= OnMapSuggested;
        Host.MapOptions.ModeSuggested -= OnModeSuggested;
        _previewTimer.Stop();
        _previewTimer.Dispose();
    }

    private void OnMapSuggested(string map) => RunOnUi(() => AddMapChoice(map));

    private void OnModeSuggested(string mode) => RunOnUi(() => AddModeChoice(mode));

    private void AddMapChoice(string map)
    {
        var mode = MapCatalog.ReadModeValue(_modeBox);
        if (!BattlefieldMapCatalog.IsSelectablePath(map) ||
            !BattlefieldModeCatalog.IsCompatible(map, mode))
            return;
        MapCatalog.GetOrAddMapItem(_mapBox, map);
    }

    private void AddModeChoice(string mode)
    {
        if (!BattlefieldModeCatalog.IsSelectableMode(mode))
            return;
        MapCatalog.GetOrAddModeItem(_modeBox, mode);
    }

    private void ApplyModeMapFilter(string? preferredMap = null)
    {
        if (_updatingMapChoices || _mapBox is null || _modeBox is null)
            return;

        var mode = MapCatalog.ReadModeValue(_modeBox);
        if (!BattlefieldModeCatalog.IsSelectableMode(mode))
            return;

        var previousMap = preferredMap ?? MapCatalog.ReadMapValue(_mapBox);
        var maps = BattlefieldModeCatalog.MapsForMode(mode);
        _updatingMapChoices = true;
        try
        {
            _mapBox.BeginUpdate();
            _mapBox.Items.Clear();
            foreach (var map in maps)
                _mapBox.Items.Add(new MapChoiceItem(map.LevelPath));
            _mapBox.EndUpdate();
        }
        finally
        {
            _updatingMapChoices = false;
        }

        var selected = maps.FirstOrDefault(map =>
            string.Equals(map.LevelPath, previousMap, StringComparison.OrdinalIgnoreCase));
        selected ??= maps.FirstOrDefault();
        MapCatalog.SelectMapValue(_mapBox, selected?.LevelPath ?? string.Empty);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0),
            MinimumSize = new Size(820, 560)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8)
        };
        header.Controls.Add(new Label
        {
            Text = "地图轮换",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 2, 12, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "// MAP ROTATION",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 8, 0, 0)
        });
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);

        root.Controls.Add(BuildEditorCard(), 0, 1);
        root.Controls.Add(BuildPreviewCard(), 1, 1);
        View.Controls.Add(root);
    }

    private Control BuildEditorCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 8, 0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };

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
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var explanation = new Label
        {
            Text = "每行：地图路径;模式;回合数。地图和模式只允许从下拉列表选择；发送会更新运行中的服务器。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        _modeBox = new HudComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        foreach (var mode in MapCatalog.KnownModes)
            _modeBox.Items.Add(new ModeChoiceItem(mode));
        _modeBox.SelectedIndexChanged += (_, _) => ApplyModeMapFilter();
        UiFactory.AddHostRow(layout, row++, "游戏模式", _modeBox);

        _mapBox = new HudComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        UiFactory.AddHostRow(layout, row++, "地图", _mapBox);

        var initialMode = Host.RoomSession.Current?.HostSettings.Mode
                          ?? Host.LanSession.Current?.Settings.Mode
                          ?? Host.RoomProfile.Mode;
        if (string.IsNullOrWhiteSpace(initialMode))
            initialMode = MapCatalog.KnownModes[0];
        MapCatalog.SelectModeValue(_modeBox, initialMode);
        var initialMap = Host.RoomSession.Current?.HostSettings.Level
                         ?? Host.LanSession.Current?.Settings.Level
                         ?? Host.RoomProfile.Level;
        SelectCompatibleMapValue(initialMap);

        _roundsBox = UiFactory.MakeNumeric(1, 50);
        UiFactory.AddHostRow(layout, row++, "回合数", _roundsBox);

        var addButton = UiFactory.MakeSmallButton("添加一行");
        addButton.Click += (_, _) => AddRotationLine();
        var addPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 0)
        };
        addPanel.Controls.Add(addButton);
        layout.Controls.Add(addPanel, 0, row);
        layout.SetColumnSpan(addPanel, 2);
        row++;

        var editorPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 230,
            Margin = new Padding(0, 8, 0, 0)
        };
        _textBox = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = UiTheme.MonoFont
        };
        _textBox.TextChanged += (_, _) => SchedulePreview();
        editorPanel.Controls.Add(_textBox);
        layout.Controls.Add(editorPanel, 0, row);
        layout.SetColumnSpan(editorPanel, 2);
        row++;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 0)
        };
        _sendButton = UiFactory.MakeSmallButton("发送轮换");
        _sendButton.Click += async (_, _) => await SendRotationAsync();
        var clearButton = UiFactory.MakeSmallButton("清空编辑框");
        clearButton.Click += (_, _) => _textBox.Clear();
        buttons.Controls.Add(_sendButton);
        buttons.Controls.Add(clearButton);
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 8, 0, 0),
            Text = "尚未发送地图轮换。"
        };
        layout.Controls.Add(_statusLabel, 0, row);
        layout.SetColumnSpan(_statusLabel, 2);

        card.Controls.Add(layout);
        return card;
    }

    private Control BuildPreviewCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var caption = new Label
        {
            Text = "轮转可视化",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(caption, 0, 0);

        _previewScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _preview = new RotationPreviewControl();
        _previewScroll.Controls.Add(_preview);
        layout.Controls.Add(_previewScroll, 0, 1);

        card.Controls.Add(layout);
        return card;
    }

    private void SchedulePreview()
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void RefreshPreview()
    {
        if (_preview is null || _preview.IsDisposed)
            return;

        if (!RotationText.TryNormalize(_textBox.Text, out var normalized, out var error))
        {
            var invalidKey = error is { Kind: RotationTextErrorKind.InvalidLine } invalid
                ? "invalid:" + invalid.LineNumber
                : "empty";
            if (string.Equals(_previewKey, invalidKey, StringComparison.Ordinal))
                return;
            _previewKey = invalidKey;
            if (error is { Kind: RotationTextErrorKind.InvalidLine } invalidLine)
                _preview.ShowInvalid(invalidLine.LineNumber);
            else
                _preview.ShowEmpty();
            return;
        }

        var key = "entries:" + normalized;
        if (string.Equals(_previewKey, key, StringComparison.Ordinal))
            return;
        _previewKey = key;

        var entries = new List<RotationPreviewEntry>();
        foreach (var line in normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(';');
            if (parts.Length != 3 ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rounds))
            {
                continue;
            }

            entries.Add(new RotationPreviewEntry(parts[0], parts[1], rounds));
        }

        if (entries.Count == 0)
            _preview.ShowEmpty();
        else
            _preview.ShowEntries(entries);
    }

    private void AddRotationLine()
    {
        var map = MapCatalog.ReadMapValue(_mapBox);
        var mode = MapCatalog.ReadModeValue(_modeBox);
        if (map.Length == 0 || mode.Length == 0 || !BattlefieldModeCatalog.IsCompatible(map, mode))
        {
            UiMessageBox.Show(View, Loc.T("请先选择地图和游戏模式。"), Loc.T("地图轮换"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var line = $"{map};{mode};{(int)_roundsBox.Value}";
        if (_textBox.TextLength > 0 && !_textBox.Text.EndsWith("\n", StringComparison.Ordinal))
            _textBox.AppendText(Environment.NewLine);
        _textBox.AppendText(line);
        _textBox.AppendText(Environment.NewLine);
        _textBox.SelectionStart = _textBox.TextLength;
        _textBox.ScrollToCaret();
    }

    private void SelectCompatibleMapValue(string? value)
    {
        var mode = MapCatalog.ReadModeValue(_modeBox);
        var selected = BattlefieldMapCatalog.ResolveSelection(value);
        if (selected is null || !BattlefieldModeCatalog.IsCompatible(selected, mode))
            selected = BattlefieldModeCatalog.MapsForMode(mode).FirstOrDefault()?.LevelPath;
        MapCatalog.SelectMapValue(_mapBox, selected ?? string.Empty);
    }

    private async Task SendRotationAsync()
    {
        if (!RotationText.TryNormalize(_textBox.Text, out var normalized, out var error))
        {
            var message = error is { Kind: RotationTextErrorKind.InvalidLine } invalid
                ? Loc.F("第 {0} 行格式无效。每行需要：地图路径;模式;正整数回合数。", invalid.LineNumber)
                : Loc.T("请至少添加一行地图轮换。");
            UiMessageBox.Show(View, message, Loc.T("地图轮换"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var count = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        if (UiMessageBox.Show(View,
                Loc.F("发送 {0} 条地图轮换？", count),
                Loc.T("地图轮换"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            await Host.SendRconAsync(RconCommands.MapRotation(normalized), Host.Lifetime);
            Host.Log.Info($"Map rotation sent ({count} entries).");
            SetStatus("{0:HH:mm:ss} 已发送 {1} 条地图轮换。", UiTheme.Success, DateTime.Now, count);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Map rotation send failed: " + ex.Message);
            SetStatus("{0:HH:mm:ss} 地图轮换发送失败。", UiTheme.Error, DateTime.Now);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("地图轮换"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
