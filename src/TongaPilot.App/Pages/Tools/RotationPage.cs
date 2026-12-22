using System;
using System.Drawing;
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
    private string _statusSource = "尚未发送地图轮换。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;

    public RotationPage(ILauncherHost host)
        : base(PageIds.Rotation, "地图轮换", host)
    {
        View.AutoScroll = true;
        BuildUi();
    }

    public override void OnActivated()
    {
        UiFactory.ClearComboBoxSelection(_mapBox);
        UiFactory.ClearComboBoxSelection(_modeBox);
        UiFactory.DeferClearSelection(_mapBox);
        UiFactory.DeferClearSelection(_modeBox);
    }

    public override object? CaptureLanguageState() =>
        new MapModeSelection(MapCatalog.ReadMapValue(_mapBox), MapCatalog.ReadModeValue(_modeBox));

    public override void RestoreLanguageState(object? state)
    {
        if (state is not MapModeSelection selection)
            return;
        MapCatalog.SelectMapValue(_mapBox, selection.Map);
        MapCatalog.SelectModeValue(_modeBox, selection.Mode);
    }

    public override void RefreshLanguage()
    {
        RefreshStatus();
    }

    public override void Dispose()
    {
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var title = new Label
        {
            Text = "地图轮换（maprotation）",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(title, 0, row);
        layout.SetColumnSpan(title, 2);
        row++;

        var explanation = new Label
        {
            Text = "每行：地图路径;模式;回合数。地图和模式使用内部值，发送会更新运行中的服务器。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1100, 5000),
            Margin = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        _mapBox = new HudComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems
        };
        UiFactory.PreventAutoSelectAll(_mapBox);
        foreach (var map in MapCatalog.KnownMaps)
            _mapBox.Items.Add(new MapChoiceItem(map));
        var initialMap = Host.RoomSession.Current?.HostSettings.Level
                         ?? Host.LanSession.Current?.Settings.Level
                         ?? Host.RoomProfile.Level;
        if (string.IsNullOrWhiteSpace(initialMap))
            initialMap = MapCatalog.KnownMaps[0];
        MapCatalog.SelectMapValue(_mapBox, initialMap);
        UiFactory.AddHostRow(layout, row++, "地图", _mapBox);

        _modeBox = new HudComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems
        };
        UiFactory.PreventAutoSelectAll(_modeBox);
        foreach (var mode in MapCatalog.KnownModes)
            _modeBox.Items.Add(new ModeChoiceItem(mode));
        var initialMode = Host.RoomSession.Current?.HostSettings.Mode
                          ?? Host.LanSession.Current?.Settings.Mode
                          ?? Host.RoomProfile.Mode;
        if (string.IsNullOrWhiteSpace(initialMode))
            initialMode = MapCatalog.KnownModes[0];
        MapCatalog.SelectModeValue(_modeBox, initialMode);
        UiFactory.AddHostRow(layout, row++, "游戏模式", _modeBox);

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
            Height = 280,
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

        View.Controls.Add(layout);
    }

    private void AddRotationLine()
    {
        var map = MapCatalog.ReadMapValue(_mapBox);
        var mode = MapCatalog.ReadModeValue(_modeBox);
        if (map.Length == 0 || mode.Length == 0)
        {
            UiMessageBox.Show(View, Loc.T("请先填写地图路径和游戏模式。"), Loc.T("地图轮换"),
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
