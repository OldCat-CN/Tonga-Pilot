using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// 启动器标签页。继承 Panel 以便背景透明，让 <see cref="LauncherTabControl"/> 的全局背景透出。
/// </summary>
internal sealed class LauncherTabPage : Panel
{
    public LauncherTabPage(string text)
    {
        Text = text;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        DoubleBuffered = true;
    }

    private bool _deferDpiChildScaling;
    private int _deferredScaleDpi;

    /// <summary>
    /// A hidden page is not painted and is refreshed lazily when it becomes
    /// visible. Skipping WinForms' recursive child scaling for that page keeps
    /// a DPI move from walking every control in every feature page; the saved
    /// baseline is used to scale its children once just before first display.
    /// </summary>
    protected override bool ScaleChildren => !_deferDpiChildScaling && base.ScaleChildren;

    internal void DeferDpiChildScaling(int dpi)
    {
        if (_deferDpiChildScaling)
            return;
        _deferDpiChildScaling = true;
        _deferredScaleDpi = dpi;
        // Keep the page's layout suspended through WinForms' synchronous DPI
        // pass. The form's matching ResumeLayout only balances its own
        // SuspendLayout; this extra count is released when the page is first
        // selected, together with the deferred child scaling below.
        SuspendLayout();
    }

    internal void EnsureDpiChildrenScaled(int dpi)
    {
        if (!_deferDpiChildScaling)
            return;

        _deferDpiChildScaling = false;
        var sourceDpi = _deferredScaleDpi;
        _deferredScaleDpi = dpi;
        if (IsDisposed)
            return;

        try
        {
            if (sourceDpi > 0 && dpi > 0 && sourceDpi != dpi)
            {
                var factor = dpi / (float)sourceDpi;
                foreach (Control child in Controls)
                    child.Scale(new SizeF(factor, factor));
            }
        }
        finally
        {
            if (!IsDisposed)
                ResumeLayout(true);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        if (clip.Width <= 0 || clip.Height <= 0)
            return;

        // Paint the shared backdrop directly. Delegating to the transparent
        // parent chain made every child repaint walk up to the main window.
        CachedSurfacePainter.PaintBackdrop(this, e.Graphics, clip);
    }
}

/// <summary>
/// 自绘标签容器：不使用原生 TabControl 的不透明背景，整条标签栏和内容区都能显示启动器背景图。
/// 对外保留原代码使用的 TabPages / SelectedTab / SelectedIndex / TabCount 接口。
/// </summary>
internal sealed class LauncherTabControl : Panel
{
    private const int TabGap = 6;
    private const int TabPaddingX = 16;
    private const int ArrowWidth = 24;
    private const int ContentPadding = 8;

    private readonly List<LauncherTabPage> _pages = new();
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;
    private int _hoverArrow = -1;
    private int _scrollOffset;
    private bool _showTabStrip = true;

    internal bool ShowTabStrip
    {
        get => _showTabStrip;
        set
        {
            if (_showTabStrip == value)
                return;
            _showTabStrip = value;
            if (!value)
            {
                _hoverIndex = -1;
                _hoverArrow = -1;
                _scrollOffset = 0;
            }
            PerformLayout();
            Invalidate();
        }
    }

    public LauncherTabControl()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabPages = new LauncherTabPageCollection(this);
    }

    public event EventHandler? SelectedIndexChanged;

    public LauncherTabPageCollection TabPages { get; }

    public int TabCount => _pages.Count;

    public LauncherTabPage? SelectedTab
    {
        get => _selectedIndex >= 0 && _selectedIndex < _pages.Count ? _pages[_selectedIndex] : null;
        set
        {
            if (value is null)
                return;
            var index = _pages.IndexOf(value);
            if (index >= 0)
                SelectedIndex = index;
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (value < -1 || value >= _pages.Count)
                return;
            if (_selectedIndex == value)
                return;

            if (_selectedIndex >= 0 && _selectedIndex < _pages.Count)
                _pages[_selectedIndex].Visible = false;

            _selectedIndex = value;

            if (_selectedIndex >= 0)
            {
                var page = _pages[_selectedIndex];
                page.Visible = true;
                page.BringToFront();
                EnsureSelectedVisible();
                // 新页面第一次显示时，旧页面和父级容器已经形成有效区域；
                // 明确把新页面整棵子树标脏一次，避免依赖 ShowWindow 的隐式重绘。
                page.Invalidate(true);
            }

            // 只重绘容器自身（标签条/露出的背景）。再次 Invalidate(true)
            // 会把已标脏的新页面所有子控件又标记一遍，切换时产生重复绘制。
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public override Rectangle DisplayRectangle
    {
        get
        {
            var width = Math.Max(0, ClientSize.Width);
            var height = Math.Max(0, ClientSize.Height - TabStripHeight);
            return new Rectangle(0, TabStripHeight, width, height);
        }
    }

    private int TabStripHeight => _showTabStrip ? Math.Max(34, Font.Height + 18) : 0;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        EnsureSelectedVisible();
        if (_showTabStrip)
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Math.Min(ClientSize.Height, TabStripHeight)));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        EnsureSelectedVisible();
        if (_showTabStrip)
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Math.Min(ClientSize.Height, TabStripHeight)));
    }

    internal void RefreshTabs()
    {
        EnsureSelectedVisible();
        if (_showTabStrip)
            Invalidate();
    }

    internal bool ContainsPage(LauncherTabPage page) => _pages.Contains(page);

    internal void DeferInactivePageScaling(int oldDpi)
    {
        var selected = SelectedTab;
        foreach (var page in _pages)
        {
            if (!ReferenceEquals(page, selected) && !page.IsDisposed)
                page.DeferDpiChildScaling(oldDpi);
        }
    }

    internal LauncherTabPage? PageAt(int index) =>
        index >= 0 && index < _pages.Count ? _pages[index] : null;

    internal void AddPage(int index, LauncherTabPage page)
    {
        if (page is null || _pages.Contains(page))
            return;

        index = Math.Clamp(index, 0, _pages.Count);
        _pages.Insert(index, page);

        page.Dock = DockStyle.Fill;
        page.Visible = false;
        Controls.Add(page);

        if (_selectedIndex < 0)
        {
            SelectedIndex = index;
        }
        else if (index <= _selectedIndex)
        {
            _selectedIndex++;
        }

        EnsureSelectedVisible();
        Invalidate();
    }

    internal bool RemovePage(LauncherTabPage page)
    {
        var index = _pages.IndexOf(page);
        if (index < 0)
            return false;

        var wasSelected = index == _selectedIndex;
        if (wasSelected)
        {
            page.Visible = false;
            _selectedIndex = -1;
        }
        else if (index < _selectedIndex)
        {
            _selectedIndex--;
        }

        _pages.RemoveAt(index);
        Controls.Remove(page);
        page.Dock = DockStyle.None;

        if (wasSelected && _pages.Count > 0)
            SelectedIndex = Math.Min(index, _pages.Count - 1);

        EnsureSelectedVisible();
        Invalidate();
        return true;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        if (clip.Width <= 0 || clip.Height <= 0)
            return;

        // 透明背景：直接复制全局背景缓存，不再逐级回溯父控件。
        CachedSurfacePainter.PaintBackdrop(this, e.Graphics, clip);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        if (!_showTabStrip)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 标签栏使用细薄的暗色衬底，让标签在背景图上更清晰。
        using (var strip = new SolidBrush(Color.FromArgb(96, 6, 12, 24)))
            g.FillRectangle(strip, 0, 0, ClientSize.Width, TabStripHeight);

        var overflow = HasOverflow;
        var contentLeft = ContentLeft;
        var contentRight = ContentRight;
        var clipState = g.Save();
        if (overflow)
            g.SetClip(new Rectangle(contentLeft, 0, Math.Max(0, contentRight - contentLeft), TabStripHeight));

        var x = contentLeft - _scrollOffset;
        for (var i = 0; i < _pages.Count; i++)
        {
            var rect = GetTabRect(i, ref x);
            var selected = i == _selectedIndex;
            var hovered = i == _hoverIndex;

            var fill = selected
                ? UiTheme.Accent
                : hovered
                    ? Color.FromArgb(148, 38, 55, 80)
                    : Color.FromArgb(104, 11, 20, 34);

            using (var path = CreateRoundedRectangle(rect, 8))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
            }

            if (selected)
            {
                using var border = new Pen(UiTheme.AccentBorder, 1f);
                using var path = CreateRoundedRectangle(rect, 8);
                g.DrawPath(border, path);
            }
            else if (hovered)
            {
                using var border = new Pen(Color.FromArgb(150, 110, 140, 180), 1f);
                using var path = CreateRoundedRectangle(rect, 8);
                g.DrawPath(border, path);
            }

            TextRenderer.DrawText(
                g,
                _pages[i].Text,
                Font,
                rect,
                selected ? Color.White : UiTheme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        g.Restore(clipState);

        if (overflow)
        {
            DrawArrow(g, LeftArrowRect, true, _scrollOffset > 0, _hoverArrow == 0);
            DrawArrow(g, RightArrowRect, false, _scrollOffset < MaxScrollOffset, _hoverArrow == 1);
        }
    }

    private void DrawArrow(Graphics g, Rectangle rect, bool left, bool enabled, bool hovered)
    {
        if (enabled)
        {
            using var brush = new SolidBrush(hovered ? UiTheme.AccentHover : UiTheme.SecondarySurface);
            g.FillRectangle(brush, rect);
        }

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var basePixelSize = Font.Unit == GraphicsUnit.Pixel
            ? Font.Size
            : Font.SizeInPoints * (96f / 72f) * scale;
        using var font = new Font(
            Font.FontFamily,
            basePixelSize + 5f * (96f / 72f) * scale,
            FontStyle.Bold,
            GraphicsUnit.Pixel);
        var text = left ? "‹" : "›";
        TextRenderer.DrawText(
            g,
            text,
            font,
            rect,
            enabled ? UiTheme.TextPrimary : UiTheme.DisabledText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private Rectangle LeftArrowRect =>
        new(0, 4, ArrowWidth, TabStripHeight - 8);

    private Rectangle RightArrowRect =>
        new(Math.Max(0, ClientSize.Width - ArrowWidth), 4, ArrowWidth, TabStripHeight - 8);

    private bool HasOverflow
    {
        get
        {
            if (!_showTabStrip || _pages.Count == 0)
                return false;
            var available = Math.Max(0, ClientSize.Width - ContentPadding * 2);
            return TotalTabWidth > available;
        }
    }

    private int ContentLeft => HasOverflow ? ArrowWidth + 4 : ContentPadding;

    private int ContentRight => HasOverflow ? Math.Max(ContentLeft, ClientSize.Width - ArrowWidth - 4) : Math.Max(ContentLeft, ClientSize.Width - ContentPadding);

    private int ViewportWidth => Math.Max(0, ContentRight - ContentLeft);

    private int MaxScrollOffset => Math.Max(0, TotalTabWidth - ViewportWidth);

    private int TotalTabWidth
    {
        get
        {
            var total = 0;
            for (var i = 0; i < _pages.Count; i++)
            {
                total += MeasureTabWidth(i);
                if (i + 1 < _pages.Count)
                    total += TabGap;
            }
            return total;
        }
    }

    private int MeasureTabWidth(int index)
    {
        var textSize = TextRenderer.MeasureText(_pages[index].Text, Font);
        return textSize.Width + TabPaddingX * 2;
    }

    private int TabLeft(int index)
    {
        var left = 0;
        for (var i = 0; i < index; i++)
            left += MeasureTabWidth(i) + TabGap;
        return left;
    }

    private void EnsureSelectedVisible()
    {
        if (!_showTabStrip || !HasOverflow || _selectedIndex < 0 || _selectedIndex >= _pages.Count)
        {
            _scrollOffset = 0;
            return;
        }

        var left = TabLeft(_selectedIndex);
        var right = left + MeasureTabWidth(_selectedIndex);
        var viewport = ViewportWidth;
        if (left - _scrollOffset < 0)
            _scrollOffset = left;
        else if (right - _scrollOffset > viewport)
            _scrollOffset = right - viewport;

        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScrollOffset);
    }

    private void ScrollBy(int delta)
    {
        var next = Math.Clamp(_scrollOffset + delta, 0, MaxScrollOffset);
        if (next == _scrollOffset)
            return;
        _scrollOffset = next;
        Invalidate(new Rectangle(0, 0, ClientSize.Width, Math.Min(ClientSize.Height, TabStripHeight)));
    }

    private Rectangle GetTabRect(int index, ref int x)
    {
        var width = MeasureTabWidth(index);
        var height = TabStripHeight - 8;
        var rect = new Rectangle(x, 4, width, height);
        x += width + TabGap;
        return rect;
    }

    private int HitTestTab(Point location)
    {
        if (!_showTabStrip)
            return -1;
        if (HasOverflow && (location.X < ContentLeft || location.X > ContentRight))
            return -1;
        var x = ContentLeft - _scrollOffset;
        for (var i = 0; i < _pages.Count; i++)
        {
            var rect = GetTabRect(i, ref x);
            if (rect.Contains(location))
                return i;
        }
        return -1;
    }

    private int HitTestArrow(Point location)
    {
        if (!_showTabStrip || !HasOverflow)
            return -1;
        if (_scrollOffset > 0 && LeftArrowRect.Contains(location))
            return 0;
        if (_scrollOffset < MaxScrollOffset && RightArrowRect.Contains(location))
            return 1;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var arrow = HitTestArrow(e.Location);
        var hit = arrow < 0 ? HitTestTab(e.Location) : -1;
        if (hit != _hoverIndex || arrow != _hoverArrow)
        {
            _hoverIndex = hit;
            _hoverArrow = arrow;
            Cursor = hit >= 0 || arrow >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Math.Min(ClientSize.Height, TabStripHeight)));
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex >= 0 || _hoverArrow >= 0)
        {
            _hoverIndex = -1;
            _hoverArrow = -1;
            Cursor = Cursors.Default;
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Math.Min(ClientSize.Height, TabStripHeight)));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;

        var arrow = HitTestArrow(e.Location);
        if (arrow >= 0)
        {
            var stride = Math.Max(80, Math.Min(180, ViewportWidth - 48));
            ScrollBy(arrow == 0 ? -stride : stride);
            return;
        }

        var hit = HitTestTab(e.Location);
        if (hit >= 0)
            SelectedIndex = hit;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!_showTabStrip || !HasOverflow)
        {
            base.OnMouseWheel(e);
            return;
        }

        var stride = Math.Max(48, Math.Min(140, ViewportWidth - 48));
        ScrollBy(e.Delta > 0 ? -stride : stride);
    }

    private static GraphicsPath CreateRoundedRectangle(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class LauncherTabPageCollection
{
    private readonly LauncherTabControl _owner;

    internal LauncherTabPageCollection(LauncherTabControl owner)
    {
        _owner = owner;
    }

    public int Count => _owner.TabCount;

    public bool Contains(LauncherTabPage page) => _owner.ContainsPage(page);

    public void Add(LauncherTabPage page) => _owner.AddPage(Count, page);

    public void Insert(int index, LauncherTabPage page) => _owner.AddPage(index, page);

    public bool Remove(LauncherTabPage page) => _owner.RemovePage(page);
}
