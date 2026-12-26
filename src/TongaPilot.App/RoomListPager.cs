using System;
using System.Drawing;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Shared page-size selector and page navigation bar for the online and LAN
/// room lists. The owning page supplies the filtered/total counts through
/// <see cref="SetState"/> and applies its own list slice when an event fires.
/// </summary>
internal sealed class RoomListPager : FlowLayoutPanel
{
    private readonly Label _sizeLabel;
    private readonly HudComboBox _sizeCombo;
    private readonly Button _firstButton;
    private readonly Button _previousButton;
    private readonly Label _pageLabel;
    private readonly Button _nextButton;
    private readonly Button _lastButton;
    private int _pageIndex;
    private int _pageCount = 1;
    private int _totalCount;
    private bool _updating;

    public RoomListPager()
    {
        Dock = DockStyle.Fill;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = true;
        FlowDirection = FlowDirection.LeftToRight;
        BackColor = Color.Transparent;
        Margin = new Padding(0, 0, 0, 4);
        Padding = new Padding(0);

        _sizeLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 6, 0)
        };
        _sizeCombo = new HudComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 78,
            Margin = new Padding(0, 3, 12, 3)
        };
        foreach (var size in LauncherSettings.RoomListPageSizes)
            _sizeCombo.Items.Add(size);
        _sizeCombo.SelectedIndexChanged += OnPageSizeSelected;

        _firstButton = MakePageButton("首页", () => RequestPage(0));
        _previousButton = MakePageButton("上一页", () => RequestPage(_pageIndex - 1));
        _pageLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Margin = new Padding(6, 8, 6, 0)
        };
        _nextButton = MakePageButton("下一页", () => RequestPage(_pageIndex + 1));
        _lastButton = MakePageButton("末页", () => RequestPage(_pageCount - 1));

        Controls.Add(_sizeLabel);
        Controls.Add(_sizeCombo);
        Controls.Add(_firstButton);
        Controls.Add(_previousButton);
        Controls.Add(_pageLabel);
        Controls.Add(_nextButton);
        Controls.Add(_lastButton);

        PageSize = LauncherSettings.DefaultRoomListPageSize;
        SetPageSize(PageSize);
        RefreshLanguage();
        SetState(0, 0);

        // Feature pages are created before they join the tab tree, so they
        // miss the form's one-time auto-scale. Size the fixed-width selector
        // from the actual device DPI instead of trusting the 96-DPI default;
        // otherwise a two-digit page size is clipped to its first digit at
        // 125%/150% DPI.
        HandleCreated += (_, _) => UpdateDpiMetrics();
        DpiChangedAfterParent += (_, _) => UpdateDpiMetrics();
        UpdateDpiMetrics();
    }

    public event EventHandler? PageChanged;

    public event EventHandler? PageSizeChanged;

    public int PageSize { get; private set; }

    public int PageIndex => _pageIndex;

    public int PageCount => _pageCount;

    public int TotalCount => _totalCount;

    public void RefreshDpiMetrics() => UpdateDpiMetrics();

    public void SetPageSize(int pageSize)
    {
        PageSize = LauncherSettings.NormalizeRoomListPageSize(pageSize);
        var index = _sizeCombo.Items.IndexOf(PageSize);
        _updating = true;
        try
        {
            if (index >= 0)
                _sizeCombo.SelectedIndex = index;
        }
        finally
        {
            _updating = false;
        }
    }

    public void SetState(int pageIndex, int totalCount)
    {
        var nextTotalCount = Math.Max(0, totalCount);
        var nextPageCount = Math.Max(1, (nextTotalCount + PageSize - 1) / PageSize);
        var nextPageIndex = Math.Clamp(pageIndex, 0, nextPageCount - 1);
        if (_totalCount == nextTotalCount &&
            _pageCount == nextPageCount &&
            _pageIndex == nextPageIndex)
        {
            return;
        }

        _totalCount = nextTotalCount;
        _pageCount = nextPageCount;
        _pageIndex = nextPageIndex;
        UpdateControls();
    }

    public void RefreshLanguage()
    {
        SetSourceText(_sizeLabel, "每页");
        SetSourceText(_firstButton, "首页");
        SetSourceText(_previousButton, "上一页");
        SetSourceText(_nextButton, "下一页");
        SetSourceText(_lastButton, "末页");
        UpdateControls();
    }

    private Button MakePageButton(string source, Action onClick)
    {
        var button = UiFactory.MakeSmallButton(source);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static void SetSourceText(Control control, string source)
    {
        control.Tag = source;
        control.Text = Loc.T(source);
    }

    private void UpdateDpiMetrics()
    {
        if (_sizeCombo is null || _sizeCombo.IsDisposed)
            return;
        var width = (int)Math.Ceiling(78f * Math.Max(1f, DeviceDpi / 96f));
        if (_sizeCombo.Width != width)
            _sizeCombo.Width = width;
    }

    private void UpdateControls()
    {
        _pageLabel.Tag = null;
        _pageLabel.Text = Loc.F(
            "第 {0} / {1} 页 · 共 {2} 个房间",
            _pageIndex + 1,
            _pageCount,
            _totalCount);
        var hasPrevious = _pageIndex > 0;
        var hasNext = _pageIndex + 1 < _pageCount;
        _firstButton.Enabled = hasPrevious;
        _previousButton.Enabled = hasPrevious;
        _nextButton.Enabled = hasNext;
        _lastButton.Enabled = hasNext;
    }

    private void OnPageSizeSelected(object? sender, EventArgs e)
    {
        if (_updating || _sizeCombo.SelectedItem is not int selected)
            return;

        selected = LauncherSettings.NormalizeRoomListPageSize(selected);
        if (selected == PageSize)
            return;

        PageSize = selected;
        PageSizeChanged?.Invoke(this, EventArgs.Empty);
        UpdateControls();
    }

    private void RequestPage(int pageIndex)
    {
        var clamped = Math.Clamp(pageIndex, 0, _pageCount - 1);
        if (clamped == _pageIndex)
            return;

        _pageIndex = clamped;
        UpdateControls();
        PageChanged?.Invoke(this, EventArgs.Empty);
    }
}
