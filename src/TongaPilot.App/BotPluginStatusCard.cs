using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal enum BotPluginLocalState
{
    Unknown,
    NotInstalled,
    NeedsRepair,
    Installed
}

internal enum BotPluginCardAction
{
    Check,
    Install,
    Update
}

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

    private BotPluginLocalState _localState = BotPluginLocalState.Unknown;
    private bool _checking;
    private bool _operationBusy;
    private bool _canUninstall;
    private BotPluginCardAction _primaryAction = BotPluginCardAction.Check;
    private string? _localCommit;
    private string? _latestCommit;
    private string _statusSource = "";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private string? _detailText;
    private int? _progressPercent;
    private bool _progressActive;
    private readonly List<StartPageButton> _canvasButtons = new();
    private RectangleF _canvasContent;
    private RectangleF _canvasHeader;
    private RectangleF _canvasCheckButton;
    private RectangleF _canvasUninstallButton;
    private RectangleF _canvasInfo;
    private RectangleF _canvasStatus;
    private RectangleF _canvasProgress;
    private float _canvasScale = 1f;

    public event EventHandler? CheckRequested;
    public event EventHandler? UninstallRequested;
    internal event EventHandler? StateChanged;

    internal IReadOnlyList<StartPageButton> CanvasButtons => _canvasButtons;

    internal bool CanvasNeedsAnimation => _progressActive && _progressPercent is null;

    internal string CheckActionCaption => _checkButton.Text;
    internal string LocalCaption => _localCaption.Text;
    internal string LocalValueText => _localValue.Text;
    internal Color LatestValueColor => _latestValue.ForeColor;
    internal bool ShowsLatestUpdateArrow =>
        _primaryAction == BotPluginCardAction.Update && _latestCommit is not null;

    internal void PerformCanvasAction(StartPageAction action)
    {
        var button = action switch
        {
            StartPageAction.BotCheck => _checkButton,
            StartPageAction.BotUninstall => _uninstallButton,
            _ => null
        };
        if (button is UiButton uiButton)
            uiButton.PerformCanvasAction();
    }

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
        ConfigureCaption(_localCaption, "本地");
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

    public void SetLocalState(BotPluginLocalState state, string? commit = null)
    {
        _localState = state;
        _localCommit = state == BotPluginLocalState.Installed ? commit : null;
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

    public void SetPrimaryAction(BotPluginCardAction action)
    {
        if (_primaryAction == action)
            return;
        _primaryAction = action;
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
        NotifyCanvasStateChanged();
    }

    public void SetProgress(int? percent, bool active)
    {
        _progressPercent = active ? percent : null;
        _progressActive = active;
        _progress.SetProgress(percent, active);
        NotifyCanvasStateChanged();
    }

    public void StopProgress()
    {
        _progressPercent = null;
        _progressActive = false;
        _progress.Stop();
        NotifyCanvasStateChanged();
    }

    public void RefreshLanguage()
    {
        _progress.AccessibleName = Loc.T("下载进度");
        _localCaption.Text = Loc.T("本地");
        _localCaption.Tag = "本地";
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
        var local = _localState switch
        {
            BotPluginLocalState.Installed when _localCommit is not null => ShortCommit(_localCommit),
            BotPluginLocalState.Installed => Loc.T("提交未知"),
            BotPluginLocalState.NotInstalled => Loc.T("未安装"),
            BotPluginLocalState.NeedsRepair => Loc.T("需修复"),
            _ => "—"
        };
        _localValue.Text = local;
        _localValue.Font = LocalValueFont;
        _localValue.ForeColor = _localState switch
        {
            BotPluginLocalState.Installed when _localCommit is not null => UiTheme.TextPrimary,
            BotPluginLocalState.Installed or BotPluginLocalState.NeedsRepair => UiTheme.Warning,
            _ => UiTheme.TextMuted
        };

        _latestValue.Text = _latestCommit is null ? "—" : ShortCommit(_latestCommit);
        _latestValue.Font = LatestValueFont;
        _latestValue.ForeColor = _latestCommit is null
            ? UiTheme.TextMuted
            : _primaryAction == BotPluginCardAction.Update ? UiTheme.Success : UiTheme.TextPrimary;
        _toolTip.SetToolTip(_localValue, _localState != BotPluginLocalState.Installed || _localCommit is null
            ? string.Empty
            : Loc.F("完整提交：{0}", _localCommit));
        _toolTip.SetToolTip(_latestValue, _latestCommit is null
            ? string.Empty
            : Loc.F("完整提交：{0}", _latestCommit));

        var actionSource = _checking
            ? "检查中…"
            : _primaryAction switch
            {
                BotPluginCardAction.Update => "一键更新",
                BotPluginCardAction.Install => "一键安装",
                _ => "检查更新"
            };
        _checkButton.Tag = actionSource;
        _checkButton.Text = Loc.T(actionSource);
        _checkButton.Enabled = !_checking && !_operationBusy;
        _uninstallButton.Tag = "卸载";
        _uninstallButton.Text = Loc.T("卸载");
        _uninstallButton.Enabled = _canUninstall && !_operationBusy && !_checking;

        if (_statusSource.Length == 0)
        {
            NotifyCanvasStateChanged();
            return;
        }
        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.ForeColor = _statusColor;
        _detailLabel.Text = _detailText ?? string.Empty;
        NotifyCanvasStateChanged();
    }

    private Font LocalValueFont =>
        _localState == BotPluginLocalState.Installed && _localCommit is not null
            ? UiTheme.MonoValueFont
            : UiTheme.BodyFont;

    private Font LatestValueFont =>
        _latestCommit is null ? UiTheme.BodyFont : UiTheme.MonoValueFont;

    private void NotifyCanvasStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    internal float MeasureCanvas(float width, float scale)
    {
        var horizontalPadding = (int)Math.Round(36f * scale);
        var verticalPadding = (int)Math.Round(18f * scale);

        var checkSize = StartPagePainting.MeasureStandardButton(_checkButton.Text, scale);
        var uninstallSize = StartPagePainting.MeasureStandardButton(_uninstallButton.Text, scale);
        var techHeight = TextRenderer.MeasureText(Loc.T("BOT PLUGIN"), UiTheme.TechBoldFont).Height;
        var headerHeight = Math.Max(techHeight, Math.Max(checkSize.Height, uninstallSize.Height));

        var infoHeight = Math.Max(
            Math.Max(
                TextRenderer.MeasureText(_localValue.Text, LocalValueFont).Height,
                TextRenderer.MeasureText(_latestValue.Text, LatestValueFont).Height),
            TextRenderer.MeasureText(Loc.T("本地"), UiTheme.BodyFont).Height);
        var statusHeight = Math.Max(
            TextRenderer.MeasureText(_statusLabel.Text, UiTheme.BodyFont).Height,
            TextRenderer.MeasureText(_detailLabel.Text, UiTheme.BodyFont).Height);
        return verticalPadding + headerHeight + 7f * scale + infoHeight + 5f * scale + statusHeight + 5f * scale + 9f * scale;
    }

    internal void LayoutCanvas(RectangleF cardBounds, float scale)
    {
        _canvasScale = scale;
        _canvasButtons.Clear();
        // The card's logical padding is 18/10/18/8; do not reuse the autoscaled
        // Padding property here because the canvas scales coordinates itself.
        _canvasContent = new RectangleF(
            cardBounds.Left + 18f * scale,
            cardBounds.Top + 10f * scale,
            Math.Max(0f, cardBounds.Width - 36f * scale),
            Math.Max(0f, cardBounds.Height - 18f * scale));
        var content = _canvasContent;
        if (content.Width <= 2f || content.Height <= 2f)
            return;

        var checkSize = StartPagePainting.MeasureStandardButton(_checkButton.Text, scale);
        var uninstallSize = StartPagePainting.MeasureStandardButton(_uninstallButton.Text, scale);
        var techHeight = TextRenderer.MeasureText(Loc.T("BOT PLUGIN"), UiTheme.TechBoldFont).Height;
        var headerHeight = Math.Max(techHeight, Math.Max(checkSize.Height, uninstallSize.Height));
        _canvasHeader = new RectangleF(content.Left, content.Top, content.Width, headerHeight);

        _canvasUninstallButton = new RectangleF(
            content.Right - uninstallSize.Width,
            content.Top + (headerHeight - uninstallSize.Height) / 2f,
            uninstallSize.Width,
            uninstallSize.Height);
        _canvasCheckButton = new RectangleF(
            _canvasUninstallButton.Left - 8f * scale - checkSize.Width,
            content.Top + (headerHeight - checkSize.Height) / 2f,
            checkSize.Width,
            checkSize.Height);
        _canvasButtons.Add(new StartPageButton(
            StartPageAction.BotCheck,
            _canvasCheckButton,
            Enabled && _checkButton.Enabled));
        _canvasButtons.Add(new StartPageButton(
            StartPageAction.BotUninstall,
            _canvasUninstallButton,
            Enabled && _uninstallButton.Enabled));

        var infoHeight = Math.Max(
            Math.Max(
                TextRenderer.MeasureText(_localValue.Text, LocalValueFont).Height,
                TextRenderer.MeasureText(_latestValue.Text, LatestValueFont).Height),
            TextRenderer.MeasureText(Loc.T("本地"), UiTheme.BodyFont).Height);
        _canvasInfo = new RectangleF(
            content.Left,
            _canvasHeader.Bottom + 7f * scale,
            content.Width,
            infoHeight);

        var statusHeight = Math.Max(
            TextRenderer.MeasureText(_statusLabel.Text, UiTheme.BodyFont).Height,
            TextRenderer.MeasureText(_detailLabel.Text, UiTheme.BodyFont).Height);
        _canvasStatus = new RectangleF(
            content.Left,
            _canvasInfo.Bottom + 5f * scale,
            content.Width,
            statusHeight);
        _canvasProgress = new RectangleF(
            content.Left,
            _canvasStatus.Bottom + 5f * scale,
            content.Width,
            9f * scale);
    }

    internal void DrawCanvas(
        Graphics graphics,
        StartPageAction? hovered,
        StartPageAction? pressed,
        StartPageAction? focused)
    {
        var content = _canvasContent;
        if (content.Width <= 2f || content.Height <= 2f)
            return;

        var scale = _canvasScale;
        var techHeight = TextRenderer.MeasureText(Loc.T("BOT PLUGIN"), UiTheme.TechBoldFont).Height;
        StartPagePainting.DrawStandardButton(
            graphics,
            _canvasCheckButton,
            _checkButton.Text,
            _checkButton is UiButton uiCheck ? uiCheck.Variant : UiButtonVariant.Secondary,
            Enabled && _checkButton.Enabled,
            hovered == StartPageAction.BotCheck,
            pressed == StartPageAction.BotCheck,
            focused == StartPageAction.BotCheck,
            scale);
        StartPagePainting.DrawStandardButton(
            graphics,
            _canvasUninstallButton,
            _uninstallButton.Text,
            _uninstallButton is UiButton uiUninstall ? uiUninstall.Variant : UiButtonVariant.Danger,
            Enabled && _uninstallButton.Enabled,
            hovered == StartPageAction.BotUninstall,
            pressed == StartPageAction.BotUninstall,
            focused == StartPageAction.BotUninstall,
            scale);
        DrawSingleLine(
            graphics,
            Loc.T("BOT PLUGIN"),
            UiTheme.TechBoldFont,
            new RectangleF(content.Left, content.Top, Math.Max(0f, _canvasCheckButton.Left - content.Left - 8f * scale), techHeight),
            UiTheme.Accent);

        var info = _canvasInfo;
        var captionSize = TextRenderer.MeasureText(Loc.T("本地"), UiTheme.BodyFont);
        var localCaptionX = info.Left;
        DrawSingleLine(
            graphics,
            Loc.T("本地"),
            UiTheme.BodyFont,
            new RectangleF(localCaptionX, info.Top, captionSize.Width, info.Height),
            UiTheme.TextMuted);
        var localValueX = localCaptionX + captionSize.Width + 8f * scale;
        DrawSingleLine(
            graphics,
            _localValue.Text,
            LocalValueFont,
            new RectangleF(localValueX, info.Top, Math.Max(0f, info.Width / 2f - (localValueX - info.Left)), info.Height),
            _localValue.ForeColor);

        var latestCaptionSize = TextRenderer.MeasureText(Loc.T("最新"), UiTheme.BodyFont);
        var latestCaptionX = info.Left + info.Width * 0.5f;
        DrawSingleLine(
            graphics,
            Loc.T("最新"),
            UiTheme.BodyFont,
            new RectangleF(latestCaptionX, info.Top, latestCaptionSize.Width, info.Height),
            UiTheme.TextMuted);
        var latestValueX = latestCaptionX + latestCaptionSize.Width + 8f * scale;
        DrawLatestValue(
            graphics,
            new RectangleF(latestValueX, info.Top, Math.Max(0f, info.Right - latestValueX), info.Height),
            scale);

        var status = _canvasStatus;
        var detailSize = TextRenderer.MeasureText(_detailLabel.Text, UiTheme.BodyFont);
        var detailLeft = detailSize.Width > 0 ? status.Right - detailSize.Width : status.Right;
        DrawSingleLine(
            graphics,
            _statusLabel.Text,
            UiTheme.BodyFont,
            new RectangleF(status.Left, status.Top, Math.Max(0f, detailLeft - status.Left - 8f * scale), status.Height),
            _statusLabel.ForeColor);
        if (!string.IsNullOrEmpty(_detailLabel.Text))
        {
            DrawSingleLine(
                graphics,
                _detailLabel.Text,
                UiTheme.BodyFont,
                new RectangleF(detailLeft, status.Top, detailSize.Width, status.Height),
                UiTheme.TextMuted,
                TextFormatFlags.Right);
        }

        StartPagePainting.DrawProgress(graphics, _canvasProgress, _progressPercent, _progressActive, scale);
    }

    private void DrawLatestValue(Graphics graphics, RectangleF bounds, float scale)
    {
        if (!ShowsLatestUpdateArrow)
        {
            DrawSingleLine(graphics, _latestValue.Text, LatestValueFont, bounds, _latestValue.ForeColor);
            return;
        }

        var arrowSize = Math.Max(12f, 16f * scale);
        var arrowGap = Math.Max(4f, 6f * scale);
        var arrowWidth = arrowSize + arrowGap;
        var textWidth = Math.Min(
            TextRenderer.MeasureText(_latestValue.Text, LatestValueFont).Width,
            Math.Max(0f, bounds.Width - arrowWidth));
        DrawSingleLine(
            graphics,
            _latestValue.Text,
            LatestValueFont,
            new RectangleF(bounds.Left, bounds.Top, textWidth, bounds.Height),
            _latestValue.ForeColor);
        if (textWidth <= 0f)
            return;
        StartPagePainting.DrawUpwardArrow(
            graphics,
            new RectangleF(
                bounds.Left + textWidth + arrowGap,
                bounds.Top + Math.Max(0f, (bounds.Height - arrowSize) / 2f),
                arrowSize,
                arrowSize),
            _latestValue.ForeColor,
            scale);
    }

    private static void DrawSingleLine(
        Graphics graphics,
        string? text,
        Font font,
        RectangleF bounds,
        Color color,
        TextFormatFlags extra = 0)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0f || bounds.Height <= 0f)
            return;
        TextRenderer.DrawText(
            graphics,
            text,
            font,
            Rectangle.Round(bounds),
            color,
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis |
            extra);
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
