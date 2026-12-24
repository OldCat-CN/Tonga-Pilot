using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// HUD dropdown used by the split button's arrow segment. The popup is an
/// owned, non-modal window so the main form stays visible; outside mouse
/// clicks are intercepted so dismissing the menu never falls through to the
/// start button, and keyboard navigation uses the real focusable menu rows.
/// </summary>
internal sealed class LaunchMethodMenu : Form, IMessageFilter
{
    private const int WmLeftButtonDown = 0x0201;
    private const int WmRightButtonDown = 0x0204;
    private const int WmMiddleButtonDown = 0x0207;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int WmNcRightButtonDown = 0x00A4;
    private const int WmNcMiddleButtonDown = 0x00A7;

    private const float ItemTop = 29f;
    private const float StandardItemHeight = 54f;
    private const float CustomItemHeight = 80f;
    private const float CustomInputTop = 34f;
    private const float CustomInputLeft = 31f;
    private const float BottomPadding = 23f;
    private const float HintExtra = 26f;

    private readonly float _scale;
    private readonly BfvLaunchMethod _current;
    private readonly bool _steamAvailable;
    private readonly string _initialCustomUri;
    private readonly List<LaunchMethodItemButton> _items = new();
    private readonly System.Windows.Forms.Timer _deactivateTimer;
    private UiTextBox? _customInput;
    private bool _closing;
    private bool _filterInstalled;

    public BfvLaunchMethod? SelectedMethod { get; private set; }

    public string? CustomUri { get; private set; }

    public LaunchMethodMenu(
        Rectangle anchorScreenBounds,
        int ownerDpi,
        BfvLaunchMethod current,
        bool steamAvailable,
        string? customUri)
    {
        UiFonts.SetActiveDpi(ownerDpi);
        _scale = Math.Max(1f, ownerDpi / 96f);
        _current = current;
        _steamAvailable = steamAvailable;
        _initialCustomUri = BfvLaunchOptions.NormalizeCustomUri(customUri);
        CustomUri = _initialCustomUri;

        AutoScaleMode = AutoScaleMode.None;
        Font = UiTheme.BodyFont;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = UiTheme.InputSurface;
        Text = Loc.T("选择启动方式");
        AccessibleName = Loc.T("选择启动方式");
        AccessibleRole = AccessibleRole.Dialog;

        var height = ItemTop + StandardItemHeight * 2f + CustomItemHeight + BottomPadding +
                     (_steamAvailable ? 0f : HintExtra);
        ClientSize = new Size(ScaleValue(360f), ScaleValue(height));

        BuildItems();
        UpdateRegion();
        PositionUnder(anchorScreenBounds);

        _deactivateTimer = new System.Windows.Forms.Timer { Interval = 90 };
        _deactivateTimer.Tick += (_, _) =>
        {
            _deactivateTimer.Stop();
            if (!_closing && Visible && Form.ActiveForm != this)
                CloseFromOutside();
        };
    }

    private int ScaleValue(float value) => (int)Math.Round(value * _scale);

    private void BuildItems()
    {
        var itemTop = ScaleValue(ItemTop);
        var itemHeight = ScaleValue(StandardItemHeight);
        var customHeight = ScaleValue(CustomItemHeight);
        var itemLeft = ScaleValue(10f);
        var itemWidth = ScaleValue(360f) - itemLeft * 2;

        AddMethodItem(
            BfvLaunchMethod.Steam,
            Loc.T("通过 Steam 启动"),
            _steamAvailable,
            itemTop,
            itemLeft,
            itemWidth,
            itemHeight,
            0);
        AddMethodItem(
            BfvLaunchMethod.Ea,
            Loc.T("通过 EA 启动"),
            true,
            itemTop,
            itemLeft,
            itemWidth,
            itemHeight,
            1);

        var customTop = itemTop + itemHeight * 2;
        var customItem = new LaunchMethodItemButton(
            BfvLaunchMethod.Custom,
            Loc.T("自定义"),
            string.Empty,
            _current == BfvLaunchMethod.Custom,
            _scale)
        {
            Enabled = true,
            TabStop = true,
            TabIndex = 2,
            Bounds = new Rectangle(itemLeft, customTop, itemWidth, customHeight)
        };
        customItem.Click += (_, _) => TrySelectCustom();
        _items.Add(customItem);
        Controls.Add(customItem);

        _customInput = new UiTextBox
        {
            Text = _initialCustomUri,
            HintText = Loc.T("例如：steam://run/1238810"),
            AccessibleName = Loc.T("启动 URI"),
            TabIndex = 3,
            Bounds = new Rectangle(
                itemLeft + ScaleValue(CustomInputLeft),
                customTop + ScaleValue(CustomInputTop),
                Math.Max(0, itemWidth - ScaleValue(CustomInputLeft) - ScaleValue(2f)),
                ScaleValue(30f))
        };
        Controls.Add(_customInput);
        _customInput.BringToFront();
    }

    private void AddMethodItem(
        BfvLaunchMethod method,
        string title,
        bool enabled,
        int top,
        int left,
        int width,
        int height,
        int index)
    {
        var item = new LaunchMethodItemButton(
            method,
            title,
            BfvLaunchOptions.GetUri(method, _initialCustomUri),
            method == _current,
            _scale)
        {
            Enabled = enabled,
            TabStop = enabled,
            TabIndex = index,
            Bounds = new Rectangle(left, top + index * height, width, height)
        };
        item.Click += (_, _) =>
        {
            if (_closing || !item.Enabled)
                return;
            SelectedMethod = method;
            Close();
        };
        _items.Add(item);
        Controls.Add(item);
    }

    private void TrySelectCustom()
    {
        if (_closing)
            return;

        var uri = BfvLaunchOptions.NormalizeCustomUri(_customInput?.Text);
        if (uri.Length == 0)
        {
            _customInput?.Focus();
            return;
        }

        CustomUri = uri;
        SelectedMethod = BfvLaunchMethod.Custom;
        Close();
    }

    private void PositionUnder(Rectangle anchorScreenBounds)
    {
        var area = Screen.FromPoint(anchorScreenBounds.Location).WorkingArea;
        var width = Width;
        var height = Height;
        var x = anchorScreenBounds.Left;
        var y = anchorScreenBounds.Bottom + ScaleValue(8f);

        if (x + width > area.Right)
            x = area.Right - width;
        if (x < area.Left)
            x = area.Left;
        if (y + height > area.Bottom)
            y = anchorScreenBounds.Top - height - ScaleValue(8f);
        if (y < area.Top)
            y = area.Top;

        Location = new Point(x, y);
    }

    private void UpdateRegion()
    {
        using var path = HudGeometry.CutCornerPath(
            new RectangleF(0f, 0f, Width, Height),
            Math.Max(8f, 12f * _scale),
            topLeft: true,
            bottomRight: true);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateRegion();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Application.AddMessageFilter(this);
        _filterInstalled = true;
        Activate();
        FocusInitialItem();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        var uri = BfvLaunchOptions.NormalizeCustomUri(_customInput?.Text);
        if (uri.Length > 0)
            CustomUri = uri;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_filterInstalled)
        {
            Application.RemoveMessageFilter(this);
            _filterInstalled = false;
        }
        _deactivateTimer.Stop();
        _deactivateTimer.Dispose();
        base.OnFormClosed(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_closing)
            return;
        _deactivateTimer.Stop();
        _deactivateTimer.Start();
    }

    private void CloseFromOutside()
    {
        if (_closing)
            return;
        SelectedMethod = null;
        Close();
    }

    private void FocusInitialItem()
    {
        var item = _items.FirstOrDefault(button => button.Enabled && button.IsCurrent)
                   ?? _items.FirstOrDefault(button => button.Enabled);
        if (item is not null && item.CanFocus)
            item.Focus();
        else
            Focus();
    }

    private void MoveFocus(int delta)
    {
        if (_items.Count == 0)
            return;

        var focused = _items.FindIndex(item => item.Focused);
        var start = focused >= 0 ? focused : 0;
        for (var step = 1; step <= _items.Count; step++)
        {
            var index = (start + delta * step + _items.Count * 8) % _items.Count;
            var item = _items[index];
            if (!item.Enabled)
                continue;
            item.Focus();
            return;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            CloseFromOutside();
            return;
        }

        if (_customInput is { } input && input.ContainsFocus)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                TrySelectCustom();
                return;
            }
            base.OnKeyDown(e);
            return;
        }

        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Up)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            MoveFocus(-1);
        }
        else if (e.KeyCode == Keys.Down)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            MoveFocus(1);
        }
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (!Visible || _closing)
            return false;

        switch (m.Msg)
        {
            case WmLeftButtonDown:
            case WmRightButtonDown:
            case WmMiddleButtonDown:
            case WmNcLeftButtonDown:
            case WmNcRightButtonDown:
            case WmNcMiddleButtonDown:
                if (!Bounds.Contains(Cursor.Position))
                {
                    CloseFromOutside();
                    return true;
                }
                break;
        }
        return false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(0, Width - 1f), Math.Max(0, Height - 1f));
        using var path = HudGeometry.CutCornerPath(
            bounds,
            Math.Max(8f, 12f * _scale),
            topLeft: true,
            bottomRight: true);
        using (var fill = new SolidBrush(BackColor))
            g.FillPath(fill, path);
        using (var border = new Pen(Color.FromArgb(158, UiTheme.AccentBorder), 1f))
            g.DrawPath(border, path);

        var headingRect = new Rectangle(
            ScaleValue(14f),
            ScaleValue(6f),
            Width - ScaleValue(28f),
            ScaleValue(22f));
        TextRenderer.DrawText(
            g,
            Loc.T("选择启动方式"),
            UiTheme.TechFont,
            headingRect,
            UiTheme.TextMuted,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);

        var itemTop = ScaleValue(ItemTop);
        var itemHeight = ScaleValue(StandardItemHeight);
        var customHeight = ScaleValue(CustomItemHeight);
        using (var separator = new Pen(Color.FromArgb(45, UiTheme.AccentBorder), 1f))
        {
            var rowTops = new[] { itemTop, itemTop + itemHeight, itemTop + itemHeight * 2 };
            foreach (var rowTop in rowTops)
                g.DrawLine(
                    separator,
                    ScaleValue(10f),
                    rowTop - 1,
                    Width - ScaleValue(10f),
                    rowTop - 1);
        }

        if (!_steamAvailable)
        {
            var hintRect = new Rectangle(
                ScaleValue(14f),
                itemTop + itemHeight * 2 + customHeight + ScaleValue(5f),
                Width - ScaleValue(28f),
                ScaleValue(28f));
            TextRenderer.DrawText(
                g,
                Loc.T("未检测到 Steam 版 BFV，无法选择 Steam 启动。"),
                UiTheme.TechFont,
                hintRect,
                UiTheme.TextMuted,
                TextFormatFlags.Left |
                TextFormatFlags.Top |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);
        }
    }

    private sealed class LaunchMethodItemButton : Button
    {
        private readonly float _scale;
        private bool _isHovered;

        public LaunchMethodItemButton(
            BfvLaunchMethod method,
            string title,
            string subtitle,
            bool isCurrent,
            float scale)
        {
            _scale = scale;
            Method = method;
            Title = title;
            Subtitle = subtitle;
            IsCurrent = isCurrent;

            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            BackColor = UiTheme.InputSurface;
            ForeColor = UiTheme.TextPrimary;
            Cursor = Cursors.Hand;
            Text = title;
            AccessibleName = title;
            AccessibleDescription = isCurrent
                ? subtitle + "，" + Loc.T("默认")
                : subtitle;
            AccessibleRole = AccessibleRole.PushButton;
            Font = UiTheme.SectionFont;
        }

        public BfvLaunchMethod Method { get; }

        public string Title { get; }

        public string Subtitle { get; }

        public bool IsCurrent { get; }

        private int ScaleValue(float value) => (int)Math.Round(value * _scale);

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Enabled)
                return;
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_isHovered)
                return;
            _isHovered = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (var background = new SolidBrush(UiTheme.InputSurface))
                g.FillRectangle(background, ClientRectangle);

            var highlighted = Enabled && (Focused || _isHovered);
            if (highlighted)
            {
                using var highlight = new SolidBrush(Color.FromArgb(185, UiTheme.SelectionBack));
                g.FillRectangle(highlight, ClientRectangle);
                using var accent = new Pen(UiTheme.Accent, 2f);
                g.DrawLine(accent, 1f, 1f, 1f, ClientSize.Height - 2f);
            }

            var titleColor = Enabled ? UiTheme.TextPrimary : UiTheme.DisabledText;
            var uriColor = Enabled ? UiTheme.TextMuted : Color.FromArgb(150, UiTheme.DisabledText);

            var checkSize = Math.Max(12, ScaleValue(15f));
            var checkX = ScaleValue(6f);
            var checkY = ScaleValue(9f);
            var checkRect = new Rectangle(checkX, checkY, checkSize, checkSize);
            using (var ring = new Pen(
                       Enabled ? UiTheme.AccentBorder : Color.FromArgb(160, UiTheme.DisabledText),
                       1f))
            {
                g.DrawEllipse(ring, checkRect);
            }

            if (IsCurrent)
            {
                var dotInset = Math.Max(3, ScaleValue(4f));
                using var dot = new SolidBrush(
                    Enabled ? UiTheme.Accent : Color.FromArgb(160, UiTheme.DisabledText));
                g.FillEllipse(
                    dot,
                    checkRect.X + dotInset,
                    checkRect.Y + dotInset,
                    checkRect.Width - dotInset * 2,
                    checkRect.Height - dotInset * 2);
            }

            var titleLeft = ScaleValue(31f);
            var titleRect = new Rectangle(
                titleLeft,
                ScaleValue(5f),
                Math.Max(0, ClientSize.Width - titleLeft - ScaleValue(8f)),
                ScaleValue(23f));
            TextRenderer.DrawText(
                g,
                Title,
                UiTheme.SectionFont,
                titleRect,
                titleColor,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);

            if (IsCurrent)
            {
                var badgeText = Loc.T("默认");
                var titleWidth = TextRenderer.MeasureText(Title, UiTheme.SectionFont).Width;
                var badgeFontWidth = TextRenderer.MeasureText(badgeText, UiTheme.TechFont).Width;
                var badgeWidth = badgeFontWidth + ScaleValue(10f);
                var badgeHeight = ScaleValue(16f);
                var badgeX = Math.Min(
                    ClientSize.Width - ScaleValue(8f) - badgeWidth,
                    titleLeft + titleWidth + ScaleValue(7f));
                var badgeY = ScaleValue(9f);
                var badgeRect = new Rectangle(badgeX, badgeY, badgeWidth, badgeHeight);
                using (var badgeBorder = new Pen(Color.FromArgb(120, UiTheme.AccentBorder), 1f))
                    g.DrawRectangle(badgeBorder, badgeRect.X, badgeRect.Y, badgeRect.Width, badgeRect.Height);
                TextRenderer.DrawText(
                    g,
                    badgeText,
                    UiTheme.TechFont,
                    badgeRect,
                    Enabled ? UiTheme.Accent : UiTheme.DisabledText,
                    TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine);
            }

            var uriRect = new Rectangle(
                titleLeft,
                ScaleValue(27f),
                Math.Max(0, ClientSize.Width - titleLeft - ScaleValue(8f)),
                ScaleValue(18f));
            TextRenderer.DrawText(
                g,
                Subtitle,
                UiTheme.TechFont,
                uriRect,
                uriColor,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);
        }
    }
}
