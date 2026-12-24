using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD split button used by the start page: the wide left segment starts the
/// game with the saved launch method, and the narrow right segment opens the
/// launch-method menu. It intentionally remains one focusable control so the
/// two visual segments keep a single cut-corner frame; the arrow action is
/// exposed through Alt+Down/F4 and the accessible description.
/// </summary>
internal sealed class HudSplitButton : Control
{
    private bool _hoverLeft;
    private bool _hoverArrow;
    private bool _pressedLeft;
    private bool _pressedArrow;
    private bool _keyboardPressed;
    private bool _keyboardActivated;

    public event EventHandler? DropDownRequested;

    public HudSplitButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable |
            ControlStyles.SupportsTransparentBackColor,
            true);
        SetStyle(ControlStyles.StandardClick, false);
        SetStyle(ControlStyles.StandardDoubleClick, false);

        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = UiTheme.LargeButtonFont;
        AccessibleRole = AccessibleRole.PushButton;
        Size = new Size(
            UiTheme.LargeButtonMinWidth + UiTheme.SplitArrowWidth,
            UiTheme.LargeButtonMinHeight);
        Margin = new Padding(0, 0, 12, 0);
        RefreshLocalization();
    }

    private int ArrowWidthPixels =>
        Math.Max(28, (int)Math.Round(UiTheme.SplitArrowWidth * DeviceDpi / 96f));

    private float ArrowStart => ClientSize.Width - 1f - ArrowWidthPixels;

    private bool IsArrowPoint(Point point) =>
        point.X >= Math.Floor(ArrowStart);

    public void RefreshLocalization()
    {
        AccessibleName = string.IsNullOrWhiteSpace(Text)
            ? Loc.T("选择启动方式")
            : Text;
        AccessibleDescription = Loc.T("点击启动游戏；按 Alt+向下或点击右侧箭头选择启动方式。");
        Invalidate();
    }

    internal void PerformPrimaryAction()
    {
        if (Enabled)
            OnClick(EventArgs.Empty);
    }

    internal void PerformDropDownAction()
    {
        if (Enabled)
            DropDownRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override AccessibleObject CreateAccessibilityInstance() =>
        new HudSplitButtonAccessibleObject(this);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = string.IsNullOrWhiteSpace(Text)
            ? Loc.T("选择启动方式")
            : Text;
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        if (!Enabled)
        {
            _hoverLeft = false;
            _hoverArrow = false;
            _pressedLeft = false;
            _pressedArrow = false;
            _keyboardPressed = false;
            _keyboardActivated = false;
        }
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
        _keyboardPressed = false;
        _keyboardActivated = false;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Enabled)
            return;

        var inside = ClientRectangle.Contains(e.Location);
        var left = inside && !IsArrowPoint(e.Location);
        var arrow = inside && IsArrowPoint(e.Location);
        if (left == _hoverLeft && arrow == _hoverArrow)
            return;

        _hoverLeft = left;
        _hoverArrow = arrow;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pressedLeft || _pressedArrow)
            return;
        if (!_hoverLeft && !_hoverArrow)
            return;

        _hoverLeft = false;
        _hoverArrow = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
            return;

        Focus();
        var arrow = IsArrowPoint(e.Location);
        _pressedArrow = arrow;
        _pressedLeft = !arrow;
        _hoverArrow = arrow;
        _hoverLeft = !arrow;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Enabled || e.Button != MouseButtons.Left)
            return;

        var wasArrow = _pressedArrow;
        var wasLeft = _pressedLeft;
        _pressedArrow = false;
        _pressedLeft = false;
        if (Capture)
            Capture = false;
        Invalidate();

        if (wasArrow && IsArrowPoint(e.Location))
            DropDownRequested?.Invoke(this, EventArgs.Empty);
        else if (wasLeft && ClientRectangle.Contains(e.Location) && !IsArrowPoint(e.Location))
            OnClick(EventArgs.Empty);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture)
            return;
        if (!_pressedLeft && !_pressedArrow)
            return;

        _pressedLeft = false;
        _pressedArrow = false;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.Enter or Keys.Space)
            return true;
        if (key == Keys.Down && (keyData & Keys.Alt) != 0)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
            return;

        if ((e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.F4)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            DropDownRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (_keyboardPressed)
                return;

            _keyboardPressed = true;
            _keyboardActivated = false;
            Invalidate();
            if (e.KeyCode == Keys.Enter)
            {
                _keyboardActivated = true;
                OnClick(EventArgs.Empty);
            }
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode is not (Keys.Enter or Keys.Space))
            return;

        e.Handled = true;
        e.SuppressKeyPress = true;
        if (!_keyboardPressed)
            return;

        _keyboardPressed = false;
        Invalidate();
        if (e.KeyCode == Keys.Space && !_keyboardActivated)
        {
            _keyboardActivated = true;
            OnClick(EventArgs.Empty);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Transparent corners must show the parent HUD surface.
        base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = DeviceDpi / 96f;
        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(0, ClientSize.Width - 1f), Math.Max(0, ClientSize.Height - 1f));
        if (bounds.Width <= 1f || bounds.Height <= 1f)
            return;

        var arrowWidth = ArrowWidthPixels;
        var dividerX = bounds.Right - arrowWidth;
        if (dividerX <= bounds.Left + 1f)
            return;

        var cut = Math.Max(7f, 9f * scale);
        using var path = HudGeometry.CutCornerPath(bounds, cut, topLeft: true, bottomRight: true);

        var (leftFill, rightFill, border, textColor, glow) = ResolveColors();
        if (glow.A > 0)
        {
            using var glowPen = new Pen(glow, Math.Max(4f, 5f * scale));
            g.DrawPath(glowPen, path);
        }

        using (var brush = new SolidBrush(leftFill))
            g.FillPath(brush, path);

        var arrowBounds = new RectangleF(dividerX, bounds.Top, bounds.Right - dividerX, bounds.Height);
        using (var arrowPath = HudGeometry.CutCornerPath(
                   arrowBounds,
                   cut,
                   topLeft: false,
                   bottomRight: true))
        using (var arrowBrush = new SolidBrush(rightFill))
        {
            g.FillPath(arrowBrush, arrowPath);
        }

        using (var dividerPen = new Pen(
                   Enabled ? Color.FromArgb(92, UiTheme.AccentBorder) : Color.FromArgb(80, UiTheme.DisabledText),
                   1f))
        {
            g.DrawLine(dividerPen, dividerX, bounds.Top, dividerX, bounds.Bottom);
        }

        using (var borderPen = new Pen(border, 1f))
            g.DrawPath(borderPen, path);

        if (Enabled)
        {
            using var accent = new Pen(UiTheme.Accent, 1f);
            var accentTop = bounds.Top + cut + 4f;
            var accentBottom = bounds.Bottom - 4f;
            if (accentBottom > accentTop)
            {
                g.DrawLine(
                    accent,
                    bounds.Left + 2f,
                    accentTop,
                    bounds.Left + 2f,
                    Math.Min(accentBottom, accentTop + 22f * scale));
            }
        }

        var textRect = Rectangle.Round(new RectangleF(
            bounds.Left,
            bounds.Top,
            Math.Max(0, dividerX - bounds.Left),
            bounds.Height));
        TextRenderer.DrawText(
            g,
            Text ?? string.Empty,
            Font,
            textRect,
            textColor,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);

        var arrowCenterX = dividerX + (bounds.Right - dividerX) / 2f;
        var arrowCenterY = bounds.Top + bounds.Height / 2f;
        var halfWidth = Math.Max(4f, 7f * scale);
        var halfHeight = Math.Max(2.5f, 4f * scale);
        using (var chevron = new Pen(textColor, Math.Max(1.6f, 2f * scale))
               {
                   LineJoin = LineJoin.Miter
               })
        {
            g.DrawLines(
                chevron,
                new[]
                {
                    new PointF(arrowCenterX - halfWidth, arrowCenterY - halfHeight),
                    new PointF(arrowCenterX, arrowCenterY + halfHeight),
                    new PointF(arrowCenterX + halfWidth, arrowCenterY - halfHeight)
                });
        }

        if (Focused && ShowFocusCues)
        {
            var focusBounds = RectangleF.Inflate(bounds, -3f, -3f);
            if (focusBounds.Width > 0f && focusBounds.Height > 0f)
            {
                using var focusPen = new Pen(UiTheme.FocusRing, 1f) { DashStyle = DashStyle.Dot };
                using var focusPath = HudGeometry.CutCornerPath(
                    focusBounds,
                    Math.Max(5f, 7f * scale),
                    topLeft: true,
                    bottomRight: true);
                g.DrawPath(focusPen, focusPath);
            }
        }
    }

    private (Color LeftFill, Color RightFill, Color Border, Color Text, Color Glow) ResolveColors()
    {
        if (!Enabled)
        {
            return (
                UiTheme.DisabledSurface,
                UiTheme.DisabledSurface,
                Color.FromArgb(80, UiTheme.DisabledText),
                UiTheme.DisabledText,
                Color.Transparent);
        }

        var leftPressed = _pressedLeft || (_keyboardPressed && _keyboardActivated);
        var leftHovered = _hoverLeft || (_keyboardPressed && !_keyboardActivated);
        var arrowPressed = _pressedArrow;
        var arrowHovered = _hoverArrow;

        var leftFill = leftPressed
            ? UiTheme.PrimaryPressed
            : leftHovered ? UiTheme.PrimaryHover : UiTheme.PrimarySurface;
        var rightFill = arrowPressed
            ? UiTheme.PrimaryPressed
            : arrowHovered ? UiTheme.PrimaryHover : UiTheme.PrimarySurface;
        var hot = leftPressed || leftHovered || arrowPressed || arrowHovered;
        var border = hot ? UiTheme.AccentHover : UiTheme.AccentBorder;
        var glow = hot ? Color.FromArgb(leftPressed || arrowPressed ? 38 : 64, UiTheme.Accent) : Color.FromArgb(30, UiTheme.Accent);
        return (leftFill, rightFill, border, UiTheme.TextPrimary, glow);
    }

    private sealed class HudSplitButtonAccessibleObject : ControlAccessibleObject
    {
        private readonly HudSplitButton _owner;

        public HudSplitButtonAccessibleObject(HudSplitButton owner)
            : base(owner)
        {
            _owner = owner;
        }

        public override AccessibleRole Role => AccessibleRole.PushButton;

        public override string? DefaultAction => _owner.Text;

        public override void DoDefaultAction()
        {
            _owner.PerformPrimaryAction();
        }
    }
}
