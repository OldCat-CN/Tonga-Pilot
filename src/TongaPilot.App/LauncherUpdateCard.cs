using System;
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

    public event EventHandler? CheckRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? CancelRequested;
    public event EventHandler? OpenReleaseRequested;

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
        _sourceLabel.Text = _repository.Name + " · " + _repository.OwnerRepository;
        RefreshSourceLabel();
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

    public void BeginCheck()
    {
        _state = CardState.Checking;
        _progressActive = false;
        _progressPercent = null;
        SetMessage("正在连接更新源…", UiTheme.TextMuted);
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
            _notesHeading.Text = Loc.T("更新日志");
            _notes.Text = Loc.T("检查更新后在此显示版本更新日志。");
            _notesNotice.Text = string.Empty;
            _notesNotice.Visible = false;
            return;
        }

        _notesHeading.Tag = null;
        _notesHeading.Text = Loc.F("v{0} 更新日志", _manifest.Version.ToString());
        var notes = _manifest.ResolveNotes(LauncherLocalization.CurrentLanguage);
        _notes.Text = FormatReleaseNotes(notes.Text);
        var showNotice = notes.IsFallback && notes.HasText;
        _notesNotice.Text = showNotice
            ? Loc.T("此版本暂无当前语言的更新说明，以下显示可用的原文。")
            : string.Empty;
        _notesNotice.Visible = showNotice;
    }

    private void RefreshUpdatedLabel()
    {
        if (_manifestUpdatedAtUtc is not { } updatedAtUtc)
        {
            _updatedLabel.Text = string.Empty;
            _updatedLabel.Visible = false;
            return;
        }

        var local = updatedAtUtc.ToLocalTime();
        _updatedLabel.Text = Loc.F(
            "更新于 {0}",
            local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        _updatedLabel.Visible = true;
    }

    public void SetIdleLabels()
    {
        _notesHeading.Tag = "更新日志";
        _notesHeading.Text = Loc.T("更新日志");
        ApplyState();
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

    private void RefreshSourceLabel()
    {
        _sourceLabel.Text = _repository.Name + " · " + _repository.OwnerRepository;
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
            CardState.UpdateFailed => "更新失败",
            _ => "待检查"
        });
        _stateBadge.ForeColor = _state switch
        {
            CardState.UpToDate => UiTheme.Success,
            CardState.CheckFailed or CardState.NoAsset => UiTheme.Warning,
            CardState.UpdateFailed => UiTheme.Error,
            _ => UiTheme.Accent
        };

        _currentValue.Text = LauncherVersion.Display;
        _progress.SetProgress(_progressPercent, _progressActive);
        if (_state == CardState.Checking)
            _notes.Text = string.IsNullOrEmpty(_notes.Text) ? Loc.T("检查更新后在此显示版本更新日志。") : _notes.Text;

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
    }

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
