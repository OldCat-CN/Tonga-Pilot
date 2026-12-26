using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Start-page presentation for the launcher self-updater. Business state and
/// network/file operations stay in MainForm.Update; this control only shows
/// release metadata, notes, progress and actions.
/// </summary>
internal sealed class LauncherUpdateCard : LauncherCardPanel
{
    private enum CardState
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        NoAsset,
        Downloading,
        Verifying,
        Extracting,
        Applying,
        CheckFailed,
        SourceRegression,
        UpdateFailed
    }

    private readonly Label _stateBadge = new();
    private readonly Label _currentValue = new();
    private readonly Label _latestValue = new();
    private readonly Label _sourceLabel = new();
    private readonly Label _notesHeading = new();
    private readonly Label _notesNotice = new();
    private readonly Label _updatedLabel = new();
    private readonly Label _detailLabel = new();
    private readonly UiTextBox _notes = new();
    private readonly HudProgressBar _progress = new();
    private readonly Button _checkButton = UiFactory.MakeSmallButton("检查更新");
    private readonly Button _releaseButton = UiFactory.MakeSmallButton("打开发布页");
    private readonly Button _updateButton = new UiButton { Text = "立即更新", Tag = "立即更新" };
    private readonly Button _cancelButton = UiFactory.MakeSmallButton("取消下载");

    private CardState _state = CardState.Idle;
    private LauncherUpdateRepository _repository = LauncherUpdateRepository.Default;
    private LauncherReleaseManifest? _manifest;
    private LauncherReleaseAsset? _asset;
    private DateTimeOffset? _manifestUpdatedAtUtc;
    private bool _updateAvailable;
    private string? _messageSource;
    private object?[] _messageArgs = Array.Empty<object?>();
    private Color _messageColor = UiTheme.TextMuted;
    private long _downloadReceived;
    private long? _downloadTotal;
    private int? _progressPercent;
    private bool _progressActive;
    private readonly List<StartPageButton> _canvasButtons = new();
    private RectangleF _canvasContent;
    private RectangleF _canvasHeader;
    private RectangleF _canvasCheckButton;
    private RectangleF _canvasVersionRow;
    private RectangleF _canvasSourceRow;
    private RectangleF _canvasReleaseButton;
    private RectangleF _canvasNotesHeading;
    private RectangleF _canvasUpdatedLabel;
    private RectangleF _canvasNotesNotice;
    private RectangleF _canvasProgress;
    private RectangleF _canvasDetail;
    private RectangleF _canvasUpdateButton;
    private RectangleF _canvasCancelButton;
    private RectangleF _canvasFooter;
    private float _canvasScale = 1f;

    public event EventHandler? CheckRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? CancelRequested;
    public event EventHandler? OpenReleaseRequested;
    internal event EventHandler? StateChanged;

    internal UiTextBox NotesBox => _notes;

    internal bool IsUpdateActionVisible => ControlPrewarm.IsOwnVisible(_updateButton);

    internal RectangleF CanvasNotesBounds { get; private set; }

    internal IReadOnlyList<StartPageButton> CanvasButtons => _canvasButtons;

    internal bool CanvasNeedsAnimation => _progressActive && _progressPercent is null;

    internal void PerformCanvasAction(StartPageAction action)
    {
        var button = action switch
        {
            StartPageAction.UpdateCheck => _checkButton,
            StartPageAction.UpdateRelease => _releaseButton,
            StartPageAction.UpdateNow => _updateButton,
            StartPageAction.UpdateCancel => _cancelButton,
            _ => null
        };
        if (button is UiButton uiButton)
            uiButton.PerformCanvasAction();
    }

    public LauncherUpdateCard()
    {
        Dock = DockStyle.Fill;
        Margin = new Padding(0);
        Padding = new Padding(19, 18, 19, 16);
        CardColor = UiTheme.CardFill;
        BorderColor = UiTheme.CardBorder;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 5; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var titleStack = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        titleStack.Controls.Add(new Label
        {
            Text = "// UPDATE FEED",
            Tag = "// UPDATE FEED",
            AutoSize = true,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 0, 0, 4)
        }, 0, 0);
        titleStack.Controls.Add(new Label
        {
            Text = "启动器更新",
            Tag = "启动器更新",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0)
        }, 0, 1);
        header.Controls.Add(titleStack, 0, 0);
        _checkButton.Tag = "检查更新";
        _checkButton.Text = "检查更新";
        _checkButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _checkButton.Margin = new Padding(8, 2, 0, 0);
        _checkButton.Click += (_, _) => CheckRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(_checkButton, 1, 0);
        layout.Controls.Add(header, 0, 0);

        var versionRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 6,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 13, 0, 0)
        };
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        versionRow.Controls.Add(Caption("当前"), 0, 0);
        _currentValue.Text = LauncherVersion.Display;
        _currentValue.AutoSize = true;
        _currentValue.Font = UiTheme.MonoValueFont;
        _currentValue.ForeColor = UiTheme.TextPrimary;
        _currentValue.Margin = new Padding(6, 0, 8, 0);
        versionRow.Controls.Add(_currentValue, 1, 0);
        versionRow.Controls.Add(new Label
        {
            Text = "→",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.MonoFont,
            Margin = new Padding(0, 0, 8, 0)
        }, 2, 0);
        versionRow.Controls.Add(Caption("最新"), 3, 0);
        _latestValue.Text = "—";
        _latestValue.AutoSize = true;
        _latestValue.Font = UiTheme.MonoValueFont;
        _latestValue.ForeColor = UiTheme.Accent;
        _latestValue.Margin = new Padding(6, 0, 0, 0);
        versionRow.Controls.Add(_latestValue, 4, 0);
        _stateBadge.AutoSize = true;
        _stateBadge.Font = UiTheme.BodyFont;
        _stateBadge.ForeColor = UiTheme.Accent;
        _stateBadge.Anchor = AnchorStyles.Right;
        _stateBadge.Margin = new Padding(8, 0, 0, 0);
        _stateBadge.TextAlign = ContentAlignment.MiddleRight;
        versionRow.Controls.Add(_stateBadge, 5, 0);
        layout.Controls.Add(versionRow, 0, 1);

        var sourceRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 10, 0, 0)
        };
        sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _sourceLabel.AutoSize = false;
        _sourceLabel.AutoEllipsis = true;
        _sourceLabel.Dock = DockStyle.Fill;
        _sourceLabel.TextAlign = ContentAlignment.MiddleLeft;
        _sourceLabel.MinimumSize = new Size(80, 20);
        _sourceLabel.ForeColor = UiTheme.TextMuted;
        _sourceLabel.Font = UiTheme.TechFont;
        _sourceLabel.Margin = new Padding(0, 0, 8, 0);
        _sourceLabel.Tag = null;
        sourceRow.Controls.Add(_sourceLabel, 0, 0);
        _releaseButton.Tag = "打开发布页";
        _releaseButton.Text = "打开发布页";
        _releaseButton.Visible = false;
        _releaseButton.Anchor = AnchorStyles.Right;
        _releaseButton.Margin = new Padding(0);
        _releaseButton.Click += (_, _) => OpenReleaseRequested?.Invoke(this, EventArgs.Empty);
        sourceRow.Controls.Add(_releaseButton, 1, 0);
        layout.Controls.Add(sourceRow, 0, 2);

        var notesHeadingRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 12, 0, 5)
        };
        notesHeadingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        notesHeadingRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _notesHeading.AutoSize = true;
        _notesHeading.ForeColor = UiTheme.TextSecondary;
        _notesHeading.Font = UiTheme.BodyFont;
        _notesHeading.Margin = new Padding(0);
        _notesHeading.Anchor = AnchorStyles.Left;
        notesHeadingRow.Controls.Add(_notesHeading, 0, 0);
        _updatedLabel.AutoSize = true;
        _updatedLabel.ForeColor = UiTheme.TextMuted;
        _updatedLabel.Font = UiTheme.BodyFont;
        _updatedLabel.Margin = new Padding(8, 0, 0, 0);
        _updatedLabel.Anchor = AnchorStyles.Right;
        _updatedLabel.TextAlign = ContentAlignment.MiddleRight;
        _updatedLabel.Visible = false;
        notesHeadingRow.Controls.Add(_updatedLabel, 1, 0);
        layout.Controls.Add(notesHeadingRow, 0, 3);

        _notesNotice.AutoSize = true;
        _notesNotice.MaximumSize = new Size(320, 0);
        _notesNotice.ForeColor = UiTheme.Warning;
        _notesNotice.Font = UiTheme.BodyFont;
        _notesNotice.Margin = new Padding(0, 0, 0, 5);
        _notesNotice.UseMnemonic = false;
        _notesNotice.Visible = false;
        layout.Controls.Add(_notesNotice, 0, 4);

        _notes.Multiline = true;
        _notes.ReadOnly = true;
        _notes.DisplayOnly = true;
        _notes.WordWrap = true;
        _notes.ScrollBars = ScrollBars.Vertical;
        _notes.Dock = DockStyle.Fill;
        _notes.Font = UiTheme.BodyFont;
        _notes.MinimumSize = new Size(100, 120);
        _notes.AccessibleName = Loc.T("版本更新日志");
        layout.Controls.Add(_notes, 0, 5);

        var progressRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 10, 0, 0)
        };
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        progressRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 0, 0, 4);
        progressRow.Controls.Add(_progress, 0, 0);
        _detailLabel.AutoSize = true;
        _detailLabel.ForeColor = UiTheme.TextMuted;
        _detailLabel.Font = UiTheme.BodyFont;
        _detailLabel.Margin = new Padding(0);
        _detailLabel.MaximumSize = new Size(280, 0);
        progressRow.Controls.Add(_detailLabel, 0, 1);
        layout.Controls.Add(progressRow, 0, 6);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0)
        };
        UiTheme.StyleStandardButton(_updateButton, primary: true);
        _updateButton.Tag = "立即更新";
        _updateButton.Visible = false;
        _updateButton.Click += (_, _) => UpdateRequested?.Invoke(this, EventArgs.Empty);
        actions.Controls.Add(_updateButton);
        _cancelButton.Tag = "取消下载";
        _cancelButton.Visible = false;
        _cancelButton.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        actions.Controls.Add(_cancelButton);
        UiTheme.CenterFlowChildren(actions);
        layout.Controls.Add(actions, 0, 7);

        var footerHint = new Label
        {
            Text = "更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。",
            Tag = "更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。",
            AutoSize = true,
            MaximumSize = new Size(320, 0),
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.BodyFont,
            Margin = new Padding(0, 8, 0, 0),
            UseMnemonic = false
        };
        layout.Controls.Add(footerHint, 0, 8);

        Controls.Add(layout);
        SetRepository(_repository);
        ApplyState();
    }

    public void SetRepository(LauncherUpdateRepository repository)
    {
        _repository = repository ?? LauncherUpdateRepository.Default;
        if (RefreshSourceLabel())
            NotifyCanvasStateChanged();
    }

    public void ResetForRepository(LauncherUpdateRepository repository)
    {
        _repository = repository ?? LauncherUpdateRepository.Default;
        _manifest = null;
        _asset = null;
        _updateAvailable = false;
        _state = CardState.Idle;
        _progressActive = false;
        _progressPercent = null;
        _downloadReceived = 0;
        _downloadTotal = null;
        _messageSource = null;
        _messageArgs = Array.Empty<object?>();
        _messageColor = UiTheme.TextMuted;
        _latestValue.Text = "—";
        _manifestUpdatedAtUtc = null;
        RefreshNotes();
        RefreshUpdatedLabel();
        ApplyState();
    }

    /// <summary>
    /// Shows the checking state before the network request begins so the
    /// initial visible frame already has the checking layout. The actual
    /// request remains driven by MainForm.Update.
    /// </summary>
    public void PrepareCheckDisplay()
    {
        if (_state == CardState.Checking)
            return;
        _state = CardState.Checking;
        _progressActive = false;
        _progressPercent = null;
        SetMessage("正在连接更新源…", UiTheme.TextMuted);
        ApplyState();
    }

    public void BeginCheck() => PrepareCheckDisplay();

    /// <summary>
    /// Shows the last validated manifest before a network check has completed.
    /// Cached metadata is for display only and must not enable an update action
    /// until the current check confirms both the version and the matching asset.
    /// </summary>
    public void ShowCachedManifest(
        LauncherReleaseManifest manifest,
        DateTimeOffset? manifestUpdatedAtUtc)
    {
        _manifest = manifest;
        _asset = null;
        _manifestUpdatedAtUtc = manifestUpdatedAtUtc;
        _updateAvailable = false;
        _progressActive = false;
        _progressPercent = null;
        _state = CardState.Idle;
        _latestValue.Text = "v" + manifest.Version;
        RefreshNotes();
        RefreshUpdatedLabel();
        ApplyState();
    }

    public void ApplyCheckResult(
        LauncherReleaseManifest manifest,
        LauncherReleaseAsset? asset,
        bool updateAvailable,
        DateTimeOffset? manifestUpdatedAtUtc = null)
    {
        _manifest = manifest;
        _asset = asset;
        _manifestUpdatedAtUtc = manifestUpdatedAtUtc;
        _updateAvailable = updateAvailable && asset is not null;
        _latestValue.Text = "v" + manifest.Version;
        RefreshNotes();
        RefreshUpdatedLabel();
        _progressActive = false;
        _progressPercent = null;
        if (!updateAvailable)
        {
            _state = CardState.UpToDate;
            SetMessage("已是最新正式版本。", UiTheme.Success);
        }
        else if (asset is null)
        {
            _state = CardState.NoAsset;
            SetMessage("暂无适配当前安装方式的更新包。", UiTheme.Warning);
        }
        else
        {
            _state = CardState.Available;
            SetMessage("更新包 {0:0.0} MB", UiTheme.TextMuted, asset.Size / 1048576d);
        }

        ApplyState();
    }

    public void SetCheckFailed()
    {
        _state = CardState.CheckFailed;
        _progressActive = false;
        _progressPercent = null;
        SetMessage("无法检查更新，请稍后重试。", UiTheme.Warning);
        ApplyState();
    }

    public void SetSourceRegression()
    {
        _updateAvailable = false;
        _asset = null;
        _state = CardState.SourceRegression;
        _progressActive = false;
        _progressPercent = null;
        SetMessage("更新源返回的版本低于本地缓存，已保留缓存。", UiTheme.Warning);
        ApplyState();
    }

    public void BeginDownload()
    {
        _state = CardState.Downloading;
        _downloadReceived = 0;
        _downloadTotal = _asset?.Size;
        _progressActive = true;
        _progressPercent = 0;
        SetMessage("正在下载更新包…", UiTheme.TextMuted);
        ApplyState();
    }

    public void SetDownloadProgress(LauncherUpdateDownloadProgress progress)
    {
        _downloadReceived = progress.BytesReceived;
        _downloadTotal = progress.TotalBytes ?? _asset?.Size;
        _progressActive = true;
        _progressPercent = _downloadTotal is > 0
            ? (int)Math.Clamp(Math.Round(100d * progress.BytesReceived / _downloadTotal.Value), 0, 100)
            : null;
        ApplyState();
    }

    public void SetDownloadStage(string source)
    {
        _state = source switch
        {
            "正在校验更新包…" => CardState.Verifying,
            "正在展开更新包…" => CardState.Extracting,
            "正在重启并应用更新…" => CardState.Applying,
            _ => CardState.Verifying
        };
        _progressActive = true;
        _progressPercent = _state == CardState.Verifying ? 100 : null;
        SetMessage(source, UiTheme.TextMuted);
        ApplyState();
    }

    public void SetUpdateFailed()
    {
        _state = CardState.UpdateFailed;
        _progressActive = false;
        _progressPercent = null;
        SetMessage("更新失败，现有文件未被替换。", UiTheme.Error);
        ApplyState();
    }

    public void SetCanceled()
    {
        if (_manifest is not null)
        {
            _state = _updateAvailable && _asset is not null ? CardState.Available : CardState.UpToDate;
            _messageSource = _updateAvailable && _asset is not null ? "更新包 {0:0.0} MB" : "已是最新正式版本。";
            _messageArgs = _updateAvailable && _asset is not null
                ? new object?[] { _asset.Size / 1048576d }
                : Array.Empty<object?>();
            _messageColor = UiTheme.TextMuted;
        }
        else
        {
            ResetForRepository(_repository);
            return;
        }
        _progressActive = false;
        _progressPercent = null;
        ApplyState();
    }

    public void RefreshLanguage()
    {
        RefreshSourceLabel();
        RefreshNotes();
        RefreshUpdatedLabel();
        ApplyState();
    }

    private void RefreshNotes()
    {
        if (_manifest is null)
        {
            _notesHeading.Tag = "更新日志";
            SetTextIfChanged(_notesHeading, Loc.T("更新日志"));
            SetTextIfChanged(_notes, Loc.T("检查更新后在此显示版本更新日志。"));
            SetTextIfChanged(_notesNotice, string.Empty);
            SetOwnVisible(_notesNotice, false);
            return;
        }

        _notesHeading.Tag = null;
        SetTextIfChanged(_notesHeading, Loc.F("v{0} 更新日志", _manifest.Version.ToString()));
        var notes = _manifest.ResolveNotes(LauncherLocalization.CurrentLanguage);
        SetTextIfChanged(_notes, FormatReleaseNotes(notes.Text));
        var showNotice = notes.IsFallback && notes.HasText;
        SetTextIfChanged(
            _notesNotice,
            showNotice ? Loc.T("此版本暂无当前语言的更新说明，以下显示可用的原文。") : string.Empty);
        SetOwnVisible(_notesNotice, showNotice);
    }

    private void RefreshUpdatedLabel()
    {
        if (_manifestUpdatedAtUtc is not { } updatedAtUtc)
        {
            SetTextIfChanged(_updatedLabel, string.Empty);
            SetOwnVisible(_updatedLabel, false);
            return;
        }

        var local = updatedAtUtc.ToLocalTime();
        SetTextIfChanged(
            _updatedLabel,
            Loc.F("更新于 {0}", local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        SetOwnVisible(_updatedLabel, true);
    }

    private static void SetTextIfChanged(Control control, string text)
    {
        if (!string.Equals(control.Text, text, StringComparison.Ordinal))
            control.Text = text;
    }

    private static void SetOwnVisible(Control control, bool visible)
    {
        if (ControlPrewarm.IsOwnVisible(control) != visible)
            control.Visible = visible;
    }

    public void SetIdleLabels()
    {
        _notesHeading.Tag = "更新日志";
        _notesHeading.Text = Loc.T("更新日志");
        ApplyState();
    }

    internal void LayoutCanvas(RectangleF cardBounds, float scale)
    {
        _canvasScale = scale;
        _canvasButtons.Clear();
        // Use the logical design padding rather than the autoscaled Padding
        // property: the canvas already scales every coordinate by DeviceDpi.
        var padLeft = 19f * scale;
        var padTop = 18f * scale;
        var padRight = 19f * scale;
        var padBottom = 16f * scale;
        _canvasContent = new RectangleF(
            cardBounds.Left + padLeft,
            cardBounds.Top + padTop,
            Math.Max(0f, cardBounds.Width - padLeft - padRight),
            Math.Max(0f, cardBounds.Height - padTop - padBottom));
        var content = _canvasContent;
        CanvasNotesBounds = RectangleF.Empty;
        if (content.Width <= 2f || content.Height <= 2f)
            return;

        var techSize = TextRenderer.MeasureText(Loc.T("// UPDATE FEED"), UiTheme.TechBoldFont);
        var sectionSize = TextRenderer.MeasureText(Loc.T("启动器更新"), UiTheme.SectionFont);
        var checkSize = StartPagePainting.MeasureStandardButton(_checkButton.Text, scale);
        var headerHeight = Math.Max(techSize.Height + (int)Math.Round(4f * scale) + sectionSize.Height, checkSize.Height);
        _canvasHeader = new RectangleF(content.Left, content.Top, content.Width, headerHeight);
        _canvasCheckButton = new RectangleF(
            content.Right - checkSize.Width,
            content.Top + 2f * scale,
            checkSize.Width,
            checkSize.Height);
        _canvasButtons.Add(new StartPageButton(
            StartPageAction.UpdateCheck,
            _canvasCheckButton,
            Enabled && _checkButton.Enabled));

        var versionTop = content.Top + headerHeight + 13f * scale;
        var versionHeight = Math.Max(
            Math.Max(
                TextRenderer.MeasureText(_currentValue.Text, UiTheme.MonoValueFont).Height,
                TextRenderer.MeasureText(_latestValue.Text, UiTheme.MonoValueFont).Height),
            Math.Max(
                TextRenderer.MeasureText(Loc.T("当前"), UiTheme.BodyFont).Height,
                TextRenderer.MeasureText(_stateBadge.Text, UiTheme.BodyFont).Height));
        _canvasVersionRow = new RectangleF(content.Left, versionTop, content.Width, versionHeight);

        var sourceTop = _canvasVersionRow.Bottom + 10f * scale;
        var releaseSize = StartPagePainting.MeasureStandardButton(_releaseButton.Text, scale);
        var sourceHeight = Math.Max(
            (int)Math.Round(20f * scale),
            TextRenderer.MeasureText(_sourceLabel.Text, UiTheme.TechFont).Height);
        if (ControlPrewarm.IsOwnVisible(_releaseButton))
        {
            _canvasReleaseButton = new RectangleF(
                content.Right - releaseSize.Width,
                sourceTop,
                releaseSize.Width,
                releaseSize.Height);
            sourceHeight = Math.Max(sourceHeight, releaseSize.Height);
            _canvasButtons.Add(new StartPageButton(
                StartPageAction.UpdateRelease,
                _canvasReleaseButton,
                Enabled && _releaseButton.Enabled));
        }
        else
        {
            _canvasReleaseButton = RectangleF.Empty;
        }
        _canvasSourceRow = new RectangleF(content.Left, sourceTop, content.Width, sourceHeight);

        var notesHeadingTop = _canvasSourceRow.Bottom + 12f * scale;
        var headingSize = TextRenderer.MeasureText(_notesHeading.Text, UiTheme.BodyFont);
        var updatedSize = ControlPrewarm.IsOwnVisible(_updatedLabel)
            ? TextRenderer.MeasureText(_updatedLabel.Text, UiTheme.BodyFont)
            : Size.Empty;
        var notesHeadingHeight = Math.Max(headingSize.Height, updatedSize.Height);
        _canvasNotesHeading = new RectangleF(
            content.Left,
            notesHeadingTop,
            Math.Max(0f, content.Width - (updatedSize.Width > 0 ? updatedSize.Width + 8f * scale : 0f)),
            notesHeadingHeight);
        _canvasUpdatedLabel = ControlPrewarm.IsOwnVisible(_updatedLabel)
            ? new RectangleF(
                content.Right - updatedSize.Width,
                notesHeadingTop,
                updatedSize.Width,
                notesHeadingHeight)
            : RectangleF.Empty;

        var afterHeading = notesHeadingTop + notesHeadingHeight + 5f * scale;
        if (ControlPrewarm.IsOwnVisible(_notesNotice) && !string.IsNullOrEmpty(_notesNotice.Text))
        {
            var noticeWidth = (int)Math.Round(Math.Min(content.Width, 320f * scale));
            var noticeSize = StartPagePainting.MeasureWrapped(_notesNotice.Text, UiTheme.BodyFont, noticeWidth);
            _canvasNotesNotice = new RectangleF(content.Left, afterHeading, noticeWidth, noticeSize.Height);
            afterHeading += noticeSize.Height + 5f * scale;
        }
        else
        {
            _canvasNotesNotice = RectangleF.Empty;
        }

        var detailText = _detailLabel.Text;
        var detailWidth = (int)Math.Round(Math.Min(content.Width, 280f * scale));
        var detailSize = string.IsNullOrEmpty(detailText)
            ? Size.Empty
            : StartPagePainting.MeasureWrapped(
                detailText,
                UiTheme.BodyFont,
                detailWidth);
        // Reserve a stable message slot. Otherwise the first "connecting"
        // status line appears after the start page is visible, shrinks the
        // notes region and resizes the native EDIT, which looks like a flash
        // even when the cached notes themselves did not change.
        var detailLineHeight = TextRenderer.MeasureText("Ag", UiTheme.BodyFont).Height;
        var detailSlotHeight = Math.Max(detailSize.Height, detailLineHeight * 2);

        var updateSize = ControlPrewarm.IsOwnVisible(_updateButton)
            ? StartPagePainting.MeasureStandardButton(_updateButton.Text, scale)
            : Size.Empty;
        var cancelSize = ControlPrewarm.IsOwnVisible(_cancelButton)
            ? StartPagePainting.MeasureStandardButton(_cancelButton.Text, scale)
            : Size.Empty;
        var actionHeight = Math.Max(updateSize.Height, cancelSize.Height);
        var footerText = Loc.T("更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。");
        var footerSize = StartPagePainting.MeasureWrapped(footerText, UiTheme.BodyFont, (int)Math.Round(content.Width));

        var footerTop = content.Bottom - footerSize.Height;
        _canvasFooter = new RectangleF(content.Left, footerTop, content.Width, footerSize.Height);
        var cursorBottom = footerTop - 8f * scale;

        if (actionHeight > 0)
        {
            var actionsTop = cursorBottom - actionHeight;
            var x = content.Left;
            if (updateSize.Height > 0)
            {
                _canvasUpdateButton = new RectangleF(
                    x,
                    actionsTop + (actionHeight - updateSize.Height) / 2f,
                    updateSize.Width,
                    updateSize.Height);
                x += updateSize.Width + 8f * scale;
                _canvasButtons.Add(new StartPageButton(
                    StartPageAction.UpdateNow,
                    _canvasUpdateButton,
                    Enabled && _updateButton.Enabled));
            }
            else
            {
                _canvasUpdateButton = RectangleF.Empty;
            }

            if (cancelSize.Height > 0)
            {
                _canvasCancelButton = new RectangleF(
                    x,
                    actionsTop + (actionHeight - cancelSize.Height) / 2f,
                    cancelSize.Width,
                    cancelSize.Height);
                _canvasButtons.Add(new StartPageButton(
                    StartPageAction.UpdateCancel,
                    _canvasCancelButton,
                    Enabled && _cancelButton.Enabled));
            }
            else
            {
                _canvasCancelButton = RectangleF.Empty;
            }

            cursorBottom = actionsTop - 8f * scale;
        }
        else
        {
            _canvasUpdateButton = RectangleF.Empty;
            _canvasCancelButton = RectangleF.Empty;
        }

        var detailBottom = cursorBottom;
        cursorBottom -= detailSlotHeight;
        _canvasDetail = detailSize.Height > 0
            ? new RectangleF(content.Left, detailBottom - detailSize.Height, detailWidth, detailSize.Height)
            : RectangleF.Empty;
        cursorBottom -= 4f * scale;
        cursorBottom -= 9f * scale;
        _canvasProgress = new RectangleF(content.Left, cursorBottom, content.Width, 9f * scale);
        cursorBottom -= 10f * scale;

        CanvasNotesBounds = new RectangleF(
            content.Left,
            afterHeading,
            content.Width,
            Math.Max(0f, cursorBottom - afterHeading));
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
        var header = _canvasHeader;
        var techHeight = TextRenderer.MeasureText(Loc.T("// UPDATE FEED"), UiTheme.TechBoldFont).Height;
        DrawSingleLine(
            graphics,
            Loc.T("// UPDATE FEED"),
            UiTheme.TechBoldFont,
            new RectangleF(header.Left, header.Top, header.Width, techHeight),
            UiTheme.Accent);
        DrawSingleLine(
            graphics,
            Loc.T("启动器更新"),
            UiTheme.SectionFont,
            new RectangleF(
                header.Left,
                header.Top + techHeight + 4f * scale,
                header.Width,
                Math.Max(0f, header.Height - techHeight - 4f * scale)),
            UiTheme.TextPrimary);

        StartPagePainting.DrawStandardButton(
            graphics,
            _canvasCheckButton,
            _checkButton.Text,
            _checkButton is UiButton uiCheck ? uiCheck.Variant : UiButtonVariant.Secondary,
            Enabled && _checkButton.Enabled,
            hovered == StartPageAction.UpdateCheck,
            pressed == StartPageAction.UpdateCheck,
            focused == StartPageAction.UpdateCheck,
            scale);

        var version = _canvasVersionRow;
        var textY = version.Top + (version.Height - TextRenderer.MeasureText("X", UiTheme.BodyFont).Height) / 2f;
        var x = version.Left;
        x = DrawInline(graphics, Loc.T("当前"), UiTheme.BodyFont, UiTheme.TextMuted, x, textY);
        x = DrawInline(graphics, _currentValue.Text, UiTheme.MonoValueFont, UiTheme.TextPrimary, x, version.Top);
        x = DrawInline(graphics, "→", UiTheme.MonoFont, UiTheme.TextMuted, x, textY);
        x = DrawInline(graphics, Loc.T("最新"), UiTheme.BodyFont, UiTheme.TextMuted, x, textY);
        DrawInline(graphics, _latestValue.Text, UiTheme.MonoValueFont, UiTheme.TextPrimary, x, version.Top);
        var badgeSize = TextRenderer.MeasureText(_stateBadge.Text, UiTheme.BodyFont);
        DrawSingleLine(
            graphics,
            _stateBadge.Text,
            UiTheme.BodyFont,
            new RectangleF(
                version.Right - badgeSize.Width,
                version.Top + (version.Height - badgeSize.Height) / 2f,
                badgeSize.Width,
                badgeSize.Height),
            _stateBadge.ForeColor,
            TextFormatFlags.Right);

        var sourceRight = _canvasReleaseButton.Width > 0f
            ? _canvasReleaseButton.Left - 8f * scale
            : _canvasSourceRow.Right;
        DrawSingleLine(
            graphics,
            _sourceLabel.Text,
            UiTheme.TechFont,
            new RectangleF(_canvasSourceRow.Left, _canvasSourceRow.Top, Math.Max(0f, sourceRight - _canvasSourceRow.Left), _canvasSourceRow.Height),
            UiTheme.TextMuted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (ControlPrewarm.IsOwnVisible(_releaseButton))
        {
            StartPagePainting.DrawStandardButton(
                graphics,
                _canvasReleaseButton,
                _releaseButton.Text,
                _releaseButton is UiButton uiRelease ? uiRelease.Variant : UiButtonVariant.Secondary,
                Enabled && _releaseButton.Enabled,
                hovered == StartPageAction.UpdateRelease,
                pressed == StartPageAction.UpdateRelease,
                focused == StartPageAction.UpdateRelease,
                scale);
        }

        DrawSingleLine(
            graphics,
            _notesHeading.Text,
            UiTheme.BodyFont,
            Rectangle.Round(_canvasNotesHeading),
            UiTheme.TextSecondary);
        if (ControlPrewarm.IsOwnVisible(_updatedLabel))
        {
            DrawSingleLine(
                graphics,
                _updatedLabel.Text,
                UiTheme.BodyFont,
                Rectangle.Round(_canvasUpdatedLabel),
                UiTheme.TextMuted,
                TextFormatFlags.Right);
        }

        if (ControlPrewarm.IsOwnVisible(_notesNotice) && !string.IsNullOrEmpty(_notesNotice.Text))
        {
            StartPagePainting.DrawWrapped(
                graphics,
                _notesNotice.Text,
                UiTheme.BodyFont,
                Rectangle.Round(_canvasNotesNotice),
                UiTheme.Warning);
        }

        StartPagePainting.DrawProgress(graphics, _canvasProgress, _progressPercent, _progressActive, scale);
        if (!string.IsNullOrEmpty(_detailLabel.Text))
        {
            StartPagePainting.DrawWrapped(
                graphics,
                _detailLabel.Text,
                UiTheme.BodyFont,
                Rectangle.Round(_canvasDetail),
                _detailLabel.ForeColor);
        }

        if (ControlPrewarm.IsOwnVisible(_updateButton))
        {
            StartPagePainting.DrawStandardButton(
                graphics,
                _canvasUpdateButton,
                _updateButton.Text,
                _updateButton is UiButton uiUpdate ? uiUpdate.Variant : UiButtonVariant.Primary,
                Enabled && _updateButton.Enabled,
                hovered == StartPageAction.UpdateNow,
                pressed == StartPageAction.UpdateNow,
                focused == StartPageAction.UpdateNow,
                scale);
        }
        if (ControlPrewarm.IsOwnVisible(_cancelButton))
        {
            StartPagePainting.DrawStandardButton(
                graphics,
                _canvasCancelButton,
                _cancelButton.Text,
                _cancelButton is UiButton uiCancel ? uiCancel.Variant : UiButtonVariant.Secondary,
                Enabled && _cancelButton.Enabled,
                hovered == StartPageAction.UpdateCancel,
                pressed == StartPageAction.UpdateCancel,
                focused == StartPageAction.UpdateCancel,
                scale);
        }

        StartPagePainting.DrawWrapped(
            graphics,
            Loc.T("更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。"),
            UiTheme.BodyFont,
            Rectangle.Round(_canvasFooter),
            UiTheme.TextMuted);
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

    private static float DrawInline(
        Graphics graphics,
        string? text,
        Font font,
        Color color,
        float x,
        float y)
    {
        if (string.IsNullOrEmpty(text))
            return x;
        var size = TextRenderer.MeasureText(text, font);
        TextRenderer.DrawText(
            graphics,
            text,
            font,
            new Rectangle((int)Math.Round(x), (int)Math.Round(y), size.Width, size.Height),
            color,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return x + size.Width;
    }

    private static Label Caption(string source) => new()
    {
        Text = source,
        Tag = source,
        AutoSize = true,
        ForeColor = UiTheme.TextMuted,
        Font = UiTheme.BodyFont,
        Margin = new Padding(0, 0, 0, 0)
    };

    private void SetMessage(string source, Color color, params object?[] args)
    {
        _messageSource = source;
        _messageArgs = args;
        _messageColor = color;
    }

    private bool RefreshSourceLabel()
    {
        var source = _repository.Name + " · " + _repository.OwnerRepository;
        if (string.Equals(_sourceLabel.Text, source, StringComparison.Ordinal))
            return false;
        _sourceLabel.Text = source;
        return true;
    }

    private void ApplyState()
    {
        _checkButton.Enabled = _state != CardState.Checking &&
                               _state is not (CardState.Downloading or CardState.Verifying or
                                   CardState.Extracting or CardState.Applying);
        _checkButton.Tag = "检查更新";
        _checkButton.Text = Loc.T("检查更新");

        var working = _state is CardState.Checking or CardState.Downloading or
            CardState.Verifying or CardState.Extracting or CardState.Applying;
        var canUpdate = _updateAvailable && _asset is not null &&
                        _state is CardState.Available or CardState.CheckFailed or CardState.UpdateFailed;
        _updateButton.Visible = canUpdate;
        _updateButton.Enabled = canUpdate && !working;
        _updateButton.Tag = "立即更新";
        _updateButton.Text = Loc.T("立即更新");

        _cancelButton.Visible = _state == CardState.Downloading;
        _cancelButton.Enabled = _state == CardState.Downloading;
        _cancelButton.Tag = "取消下载";
        _cancelButton.Text = Loc.T("取消下载");

        _releaseButton.Visible = _manifest is not null;
        _releaseButton.Enabled = _manifest is not null && !working;
        _releaseButton.Tag = "打开发布页";
        _releaseButton.Text = Loc.T("打开发布页");

        _stateBadge.Text = Loc.T(_state switch
        {
            CardState.Checking => "检查中…",
            CardState.UpToDate => "已是最新",
            CardState.Available => "有新版本",
            CardState.NoAsset => "无可用更新包",
            CardState.Downloading => "下载中",
            CardState.Verifying => "校验中",
            CardState.Extracting => "展开中",
            CardState.Applying => "重启中",
            CardState.CheckFailed => "检查失败",
            CardState.SourceRegression => "更新源异常",
            CardState.UpdateFailed => "更新失败",
            _ => "待检查"
        });
        _stateBadge.ForeColor = _state switch
        {
            CardState.UpToDate => UiTheme.Success,
            CardState.CheckFailed or CardState.NoAsset or CardState.SourceRegression => UiTheme.Warning,
            CardState.UpdateFailed => UiTheme.Error,
            _ => UiTheme.Accent
        };

        _currentValue.Text = LauncherVersion.Display;
        _progress.SetProgress(_progressPercent, _progressActive);
        if (_state == CardState.Checking && string.IsNullOrEmpty(_notes.Text))
            _notes.Text = Loc.T("检查更新后在此显示版本更新日志。");

        if (_state == CardState.Downloading && _downloadTotal is > 0)
        {
            _detailLabel.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.0} / {1:0.0} MB",
                _downloadReceived / 1048576d,
                _downloadTotal.Value / 1048576d);
        }
        else if (_messageSource is not null)
        {
            _detailLabel.Text = _messageArgs.Length == 0
                ? Loc.T(_messageSource)
                : Loc.F(_messageSource, _messageArgs);
        }
        else
        {
            _detailLabel.Text = string.Empty;
        }
        _detailLabel.ForeColor = _messageColor;
        NotifyCanvasStateChanged();
    }

    private void NotifyCanvasStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    private static string FormatReleaseNotes(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return Loc.T("此版本未提供更新说明。");

        var builder = new StringBuilder();
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ", StringComparison.Ordinal))
                continue;
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                builder.Append("■ ").AppendLine(line[3..].Trim());
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                builder.Append("▪ ").AppendLine(line[4..].Trim());
                continue;
            }
            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                builder.Append("• ").AppendLine(line[2..].Trim());
                continue;
            }
            builder.AppendLine(line.Replace("**", string.Empty, StringComparison.Ordinal));
        }

        var text = builder.ToString().Trim();
        return text.Length == 0 ? Loc.T("此版本未提供更新说明。") : text;
    }
}
