using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Start-page status card for the Bot plugin. It owns only presentation state;
/// network checks and installation stay in the launcher shell and Core.
/// </summary>
internal sealed class BotPluginStatusCard : LauncherCardPanel
{
    private readonly Label _localCaption = new();
    private readonly Label _latestCaption = new();
    private readonly Label _localValue = new();
    private readonly Label _latestValue = new();
    private readonly Label _statusLabel = new();
    private readonly Label _detailLabel = new();
    private readonly HudProgressBar _progress = new();
    private readonly Button _checkButton = UiFactory.MakeSmallButton("检查更新");
    private readonly Button _uninstallButton = new UiButton { Text = "卸载", Tag = "卸载" };
    private readonly ToolTip _toolTip = new();

    private bool _installed;
    private bool _unavailable;
    private bool _checking;
    private bool _operationBusy;
    private bool _canUninstall;
    private string? _installedCommit;
    private string? _latestCommit;
    private string _statusSource = "";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private string? _detailText;

    public event EventHandler? CheckRequested;
    public event EventHandler? UninstallRequested;

    public BotPluginStatusCard()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 0, 12);
        Padding = new Padding(18, 10, 18, 8);
        CardColor = UiTheme.PanelSurface;
        BorderColor = UiTheme.CardBorder;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label
        {
            Text = "BOT PLUGIN",
            Tag = "BOT PLUGIN",
            AutoSize = true,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        }, 0, 0);
        _checkButton.Tag = "检查更新";
        _checkButton.Text = "检查更新";
        _checkButton.Anchor = AnchorStyles.Right;
        _checkButton.Margin = new Padding(0, 0, 8, 0);
        _checkButton.Click += (_, _) => CheckRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(_checkButton, 1, 0);
        UiTheme.StyleStandardButton(_uninstallButton, danger: true);
        _uninstallButton.Tag = "卸载";
        _uninstallButton.Text = "卸载";
        _uninstallButton.Anchor = AnchorStyles.Right;
        _uninstallButton.Margin = new Padding(0);
        _uninstallButton.Enabled = false;
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(_uninstallButton, 2, 0);
        layout.Controls.Add(header, 0, 0);

        var info = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 7, 0, 0)
        };
        info.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        info.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        ConfigureCaption(_localCaption, "本机");
        ConfigureCaption(_latestCaption, "最新");
        ConfigureValue(_localValue);
        ConfigureValue(_latestValue);
        info.Controls.Add(_localCaption, 0, 0);
        info.Controls.Add(_localValue, 1, 0);
        info.Controls.Add(_latestCaption, 2, 0);
        info.Controls.Add(_latestValue, 3, 0);
        layout.Controls.Add(info, 0, 1);

        var status = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 5, 0, 0)
        };
        status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _statusLabel.AutoSize = true;
        _statusLabel.Font = UiTheme.BodyFont;
        _statusLabel.Anchor = AnchorStyles.Left;
        _statusLabel.Margin = new Padding(0);
        status.Controls.Add(_statusLabel, 0, 0);
        _detailLabel.AutoSize = true;
        _detailLabel.Font = UiTheme.BodyFont;
        _detailLabel.ForeColor = UiTheme.TextMuted;
        _detailLabel.Anchor = AnchorStyles.Right;
        _detailLabel.Margin = new Padding(0);
        status.Controls.Add(_detailLabel, 1, 0);
        layout.Controls.Add(status, 0, 2);

        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 5, 0, 0);
        layout.Controls.Add(_progress, 0, 3);
        Controls.Add(layout);
        RefreshDynamicText();
    }

    public void SetLocal(bool installed, string? commit, bool unavailable = false)
    {
        _installed = installed;
        _installedCommit = commit;
        _unavailable = unavailable;
        RefreshDynamicText();
    }

    public void SetLatest(string? commit)
    {
        _latestCommit = commit;
        RefreshDynamicText();
    }

    public void SetCheckBusy(bool checking)
    {
        _checking = checking;
        RefreshDynamicText();
    }

    public void SetOperationBusy(bool busy)
    {
        _operationBusy = busy;
        RefreshDynamicText();
    }

    public void SetUninstallAvailable(bool available)
    {
        _canUninstall = available;
        RefreshDynamicText();
    }

    public void SetStatus(string source, Color color, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusColor = color;
        RefreshDynamicText();
    }

    public void SetDetail(string? text)
    {
        _detailText = text;
        _detailLabel.Text = text ?? string.Empty;
    }

    public void SetProgress(int? percent, bool active)
    {
        _progress.SetProgress(percent, active);
    }

    public void StopProgress()
    {
        _progress.Stop();
    }

    public void RefreshLanguage()
    {
        _progress.AccessibleName = Loc.T("下载进度");
        _localCaption.Text = Loc.T("本机");
        _localCaption.Tag = "本机";
        _latestCaption.Text = Loc.T("最新");
        _latestCaption.Tag = "最新";
        if (_statusSource.Length > 0)
        {
            _statusLabel.Tag = null;
            _statusLabel.Text = _statusArgs.Length == 0
                ? Loc.T(_statusSource)
                : Loc.F(_statusSource, _statusArgs);
            _statusLabel.ForeColor = _statusColor;
        }
        RefreshDynamicText();
    }

    public static string FormatDownloadDetail(long received, long? total)
    {
        if (total is > 0)
        {
            var percent = Math.Clamp((int)Math.Round(received * 100d / total.Value), 0, 100);
            return string.Format(CultureInfo.InvariantCulture, "{0}% · {1:0.0} / {2:0.0} MB",
                percent, received / 1048576d, total.Value / 1048576d);
        }
        return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", received / 1048576d);
    }

    private void ConfigureCaption(Label label, string source)
    {
        label.Text = source;
        label.Tag = source;
        label.AutoSize = true;
        label.Font = UiTheme.BodyFont;
        label.ForeColor = UiTheme.TextMuted;
        label.Anchor = AnchorStyles.Left;
        label.Margin = new Padding(0, 0, 8, 0);
    }

    private static void ConfigureValue(Label label)
    {
        label.AutoSize = true;
        label.Font = UiTheme.MonoValueFont;
        label.ForeColor = UiTheme.TextPrimary;
        label.Anchor = AnchorStyles.Left;
        label.Margin = new Padding(0, 0, 24, 0);
    }

    private void RefreshDynamicText()
    {
        var local = _unavailable
            ? "—"
            : !_installed
                ? Loc.T("未安装")
                : _installedCommit is null
                    ? Loc.T("提交未知")
                    : ShortCommit(_installedCommit);
        _localValue.Text = local;
        _localValue.Font = _installed && !_unavailable && _installedCommit is not null
            ? UiTheme.MonoValueFont
            : UiTheme.BodyFont;
        _localValue.ForeColor = _unavailable || !_installed
            ? UiTheme.TextMuted
            : _installedCommit is null
                ? UiTheme.Warning
                : UiTheme.TextPrimary;

        _latestValue.Text = _latestCommit is null ? "—" : ShortCommit(_latestCommit);
        _latestValue.Font = _latestCommit is null ? UiTheme.BodyFont : UiTheme.MonoValueFont;
        _latestValue.ForeColor = _latestCommit is null ? UiTheme.TextMuted : UiTheme.TextPrimary;
        _toolTip.SetToolTip(_localValue, _installedCommit is null
            ? string.Empty
            : Loc.F("完整提交：{0}", _installedCommit));
        _toolTip.SetToolTip(_latestValue, _latestCommit is null
            ? string.Empty
            : Loc.F("完整提交：{0}", _latestCommit));

        _checkButton.Tag = _checking ? "检查中…" : "检查更新";
        _checkButton.Text = Loc.T(_checking ? "检查中…" : "检查更新");
        _checkButton.Enabled = !_checking && !_operationBusy;
        _uninstallButton.Tag = "卸载";
        _uninstallButton.Text = Loc.T("卸载");
        _uninstallButton.Enabled = _canUninstall && !_operationBusy && !_checking;

        if (_statusSource.Length == 0)
            return;
        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.ForeColor = _statusColor;
        _detailLabel.Text = _detailText ?? string.Empty;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private static string ShortCommit(string commit) =>
        commit[..Math.Min(8, commit.Length)].ToLowerInvariant();
}
