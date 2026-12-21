using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD numeric input with custom-drawn up/down spin buttons. It replaces the
/// native NumericUpDown so the field frame, focus state and spin glyphs follow
/// the launcher palette while preserving typed input, keyboard stepping, mouse
/// wheel stepping and the public Value range API used by the pages.
/// </summary>
internal sealed class UiNumericUpDown : UserControl
{
    private enum SpinPart
    {
        None,
        Up,
        Down
    }

    private readonly InnerEdit _edit;
    private decimal _minimum;
    private decimal _maximum = 100m;
    private decimal _increment = 1m;
    private decimal _value;
    private int _decimalPlaces;
    private bool _thousandsSeparator;
    private SpinPart _hoverPart;
    private SpinPart _pressedPart;
    private bool _hovered;

    public UiNumericUpDown()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        ForeColor = Color.White;
        AutoSize = false;
        Size = new Size(120, UiTheme.InputHeight);
        MinimumSize = new Size(60, UiTheme.InputHeight);
        Padding = new Padding(0);
        Margin = new Padding(0);
        TabStop = false;
        AccessibleRole = AccessibleRole.SpinButton;

        _edit = new InnerEdit(this)
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.InputSurface,
            ForeColor = Color.White,
            TabStop = true,
            AutoSize = true
        };
        _edit.Enter += (_, _) =>
        {
            DeferClearSelectAll();
            UpdateEditAppearance();
            Invalidate();
        };
        _edit.Leave += (_, _) =>
        {
            CommitEdit(reformat: true);
            UpdateEditAppearance();
            Invalidate();
        };
        _edit.KeyDown += OnEditKeyDown;
        _edit.KeyPress += OnEditKeyPress;
        _edit.MouseEnter += (_, _) => SetHovered(true);
        _edit.MouseLeave += (_, _) => SetHovered(false);
        Controls.Add(_edit);

        FontChanged += (_, _) =>
        {
            if (_edit is null)
                return;
            _edit.Font = Font;
            PerformLayout();
        };
        DpiChangedAfterParent += (_, _) =>
        {
            UpdateWindowRegion();
            PerformLayout();
            Invalidate();
        };

        _edit.Text = FormatValue();
    }

    public event EventHandler? ValueChanged;

    public decimal Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            if (_maximum < _minimum)
                _maximum = _minimum;
            SetValueCore(_value, updateText: true);
            Invalidate();
        }
    }

    public decimal Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value;
            if (_minimum > _maximum)
                _minimum = _maximum;
            SetValueCore(_value, updateText: true);
            Invalidate();
        }
    }

    public decimal Value
    {
        get => _value;
        set => SetValueCore(value, updateText: true);
    }

    public decimal Increment
    {
        get => _increment;
        set
        {
            if (value <= 0m)
                throw new ArgumentOutOfRangeException(nameof(value));
            _increment = value;
        }
    }

    public int DecimalPlaces
    {
        get => _decimalPlaces;
        set
        {
            if (value < 0 || value > 28)
                throw new ArgumentOutOfRangeException(nameof(value));
            _decimalPlaces = value;
            SetValueCore(_value, updateText: true);
        }
    }

    public bool ThousandsSeparator
    {
        get => _thousandsSeparator;
        set
        {
            _thousandsSeparator = value;
            if (!_edit.Focused)
                _edit.Text = FormatValue();
        }
    }

    public new bool Focus() => _edit.Focus();

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateWindowRegion();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateWindowRegion();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_edit is null || _edit.IsDisposed)
            return;

        var border = 1;
        var left = border + Math.Max(1, (int)Math.Round(8f * DeviceDpi / 96f));
        var right = SpinLeft - Math.Max(1, (int)Math.Round(4f * DeviceDpi / 96f));
        var width = Math.Max(1, right - left);
        var available = Math.Max(1, ClientSize.Height - border * 2);
        var height = Math.Min(available, Math.Max(1, _edit.PreferredHeight));
        var top = border + Math.Max(0, (available - height) / 2);
        var bounds = new Rectangle(left, top, width, height);
        if (_edit.Bounds != bounds)
            _edit.Bounds = bounds;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var rect = new RectangleF(0.5f, 0.5f, bounds.Width - 1f, bounds.Height - 1f);
        using var path = HudGeometry.CutCornerPath(rect, CutSize, topLeft: true, bottomRight: true);
        using var fill = new SolidBrush(GetSurfaceColor());
        g.FillPath(fill, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var spinLeft = SpinLeft;
        var spinWidth = SpinWidth;
        var separator = !Enabled ? UiTheme.DisabledText : UiTheme.InputBorder;

        var spinArea = new Rectangle(spinLeft, 1, spinWidth, Math.Max(1, bounds.Height - 2));
        var upRect = new Rectangle(spinArea.Left, spinArea.Top, spinArea.Width, Math.Max(1, spinArea.Height / 2));
        var downRect = new Rectangle(
            spinArea.Left,
            upRect.Bottom,
            spinArea.Width,
            Math.Max(1, spinArea.Bottom - upRect.Bottom));

        if (Enabled)
        {
            if (_pressedPart == SpinPart.Up)
                FillSpinButton(g, upRect, UiTheme.SelectionBack);
            else if (_pressedPart == SpinPart.Down)
                FillSpinButton(g, downRect, UiTheme.SelectionBack);
            else if (_hoverPart == SpinPart.Up)
                FillSpinButton(g, upRect, UiTheme.SecondaryHover);
            else if (_hoverPart == SpinPart.Down)
                FillSpinButton(g, downRect, UiTheme.SecondaryHover);
        }

        using (var pen = new Pen(separator, 1f))
        {
            g.DrawLine(pen, spinLeft, 1, spinLeft, bounds.Height - 1);
            g.DrawLine(pen, spinLeft, upRect.Bottom, bounds.Width - 1, upRect.Bottom);
        }

        DrawSpinGlyph(g, upRect, isUp: true, scale);
        DrawSpinGlyph(g, downRect, isUp: false, scale);

        var rect = new RectangleF(0.5f, 0.5f, bounds.Width - 1f, bounds.Height - 1f);
        using var path = HudGeometry.CutCornerPath(rect, CutSize, topLeft: true, bottomRight: true);
        using var border = new Pen(GetBorderColor(), 1f);
        g.DrawPath(border, path);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        UpdateEditAppearance();
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(false);
        if (Capture)
            return;
        if (_hoverPart != SpinPart.None)
        {
            _hoverPart = SpinPart.None;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var part = HitTestSpin(e.Location);
        if (_hoverPart == part)
            return;
        _hoverPart = part;
        Cursor = part == SpinPart.None ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;

        if (!Enabled)
            return;

        var part = HitTestSpin(e.Location);
        if (part == SpinPart.None)
        {
            _edit.Focus();
            return;
        }

        _pressedPart = part;
        Capture = true;
        _edit.Focus();
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
            return;

        var part = _pressedPart;
        _pressedPart = SpinPart.None;
        if (Capture)
            Capture = false;

        if (part != SpinPart.None && part == HitTestSpin(e.Location))
            Step(part == SpinPart.Up ? 1 : -1, 1);

        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture)
            return;
        if (_pressedPart != SpinPart.None)
        {
            _pressedPart = SpinPart.None;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Enabled || e.Delta == 0)
            return;

        var steps = Math.Max(1, Math.Abs(e.Delta) / SystemInformation.MouseWheelScrollDelta);
        Step(e.Delta > 0 ? 1 : -1, steps);
    }

    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Up:
                Step(1, 1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Down:
                Step(-1, 1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.PageUp:
                Step(1, 10);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.PageDown:
                Step(-1, 10);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Enter:
                CommitEdit(reformat: true);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Escape:
                _edit.Text = FormatValue();
                _edit.SelectAll();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
        }
    }

    private void OnEditKeyPress(object? sender, KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar) || char.IsDigit(e.KeyChar))
            return;

        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        if (_decimalPlaces > 0 && separator.Length == 1 && e.KeyChar == separator[0])
            return;
        if (_thousandsSeparator &&
            CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator.Length == 1 &&
            e.KeyChar == CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator[0])
        {
            return;
        }
        if (_minimum < 0m && e.KeyChar == '-')
            return;
        if (e.KeyChar == '+')
            return;

        e.Handled = true;
    }

    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered)
            return;
        _hovered = hovered;
        if (!hovered && !Capture)
            _hoverPart = SpinPart.None;
        Invalidate();
    }

    private void DeferClearSelectAll()
    {
        if (_edit.IsDisposed || !_edit.IsHandleCreated)
            return;

        try
        {
            _edit.BeginInvoke((Action)(() =>
            {
                if (_edit.IsDisposed)
                    return;
                if (_edit.SelectionLength > 0 && _edit.SelectionLength == _edit.TextLength)
                {
                    _edit.SelectionStart = _edit.TextLength;
                    _edit.SelectionLength = 0;
                }
            }));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void UpdateEditAppearance()
    {
        _edit.BackColor = _edit.Focused
            ? UiTheme.InputSurfaceFocus
            : (Enabled ? UiTheme.InputSurface : UiTheme.InputDisabled);
        _edit.ForeColor = Enabled ? ForeColor : UiTheme.DisabledText;
    }

    private void SetValueCore(decimal candidate, bool updateText)
    {
        var clamped = Math.Min(_maximum, Math.Max(_minimum, candidate));
        if (_decimalPlaces == 0)
        {
            clamped = Math.Round(clamped, 0, MidpointRounding.AwayFromZero);
        }
        else
        {
            clamped = Math.Round(clamped, _decimalPlaces, MidpointRounding.AwayFromZero);
        }

        var changed = clamped != _value;
        _value = clamped;
        if (updateText)
            _edit.Text = FormatValue();
        if (changed)
            ValueChanged?.Invoke(this, EventArgs.Empty);
        if (IsHandleCreated)
            Invalidate();
    }

    private void CommitEdit(bool reformat)
    {
        if (TryParseEdit(out var parsed))
        {
            SetValueCore(parsed, updateText: reformat);
            if (reformat)
                _edit.Text = FormatValue();
        }
        else if (reformat)
        {
            _edit.Text = FormatValue();
        }
    }

    private bool TryParseEdit(out decimal result)
    {
        var text = _edit.Text.Trim();
        if (text.Length == 0)
        {
            result = 0m;
            return false;
        }

        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out result))
            return true;
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }

    private void Step(int direction, int count)
    {
        if (!Enabled)
            return;

        CommitEdit(reformat: false);
        var delta = _increment * Math.Max(1, count) * direction;
        SetValueCore(_value + delta, updateText: true);
    }

    private string FormatValue()
    {
        var format = (_thousandsSeparator ? "N" : "F") +
            _decimalPlaces.ToString(CultureInfo.InvariantCulture);
        return _value.ToString(format, CultureInfo.CurrentCulture);
    }

    private void HandleWheelDelta(int delta)
    {
        if (!Enabled || delta == 0)
            return;
        var steps = Math.Max(1, Math.Abs(delta) / SystemInformation.MouseWheelScrollDelta);
        Step(delta > 0 ? 1 : -1, steps);
    }

    private SpinPart HitTestSpin(Point location)
    {
        var spinLeft = SpinLeft;
        if (location.X < spinLeft || location.X >= ClientSize.Width || location.Y < 1 || location.Y >= ClientSize.Height - 1)
            return SpinPart.None;

        var middle = ClientSize.Height / 2;
        return location.Y < middle ? SpinPart.Up : SpinPart.Down;
    }

    private void DrawSpinGlyph(Graphics graphics, Rectangle rect, bool isUp, float scale)
    {
        var canStep = Enabled && (isUp ? _value < _maximum : _value > _minimum);
        var color = !Enabled ? UiTheme.DisabledText
            : canStep ? (_hoverPart == (isUp ? SpinPart.Up : SpinPart.Down) ||
                         _pressedPart == (isUp ? SpinPart.Up : SpinPart.Down)
                ? UiTheme.AccentHover
                : UiTheme.Accent)
            : UiTheme.DisabledText;

        var halfWidth = 3.5f * scale;
        var halfHeight = 2.5f * scale;
        var cx = rect.Left + rect.Width / 2f;
        var cy = rect.Top + rect.Height / 2f;
        var points = isUp
            ? new[]
            {
                new PointF(cx, cy - halfHeight),
                new PointF(cx + halfWidth, cy + halfHeight),
                new PointF(cx - halfWidth, cy + halfHeight)
            }
            : new[]
            {
                new PointF(cx, cy + halfHeight),
                new PointF(cx + halfWidth, cy - halfHeight),
                new PointF(cx - halfWidth, cy - halfHeight)
            };

        using var brush = new SolidBrush(color);
        graphics.FillPolygon(brush, points);
    }

    private static void FillSpinButton(Graphics graphics, Rectangle rect, Color color)
    {
        using var brush = new SolidBrush(color);
        graphics.FillRectangle(brush, rect);
    }

    private Color GetSurfaceColor()
    {
        if (!Enabled)
            return UiTheme.InputDisabled;
        return _edit.Focused ? UiTheme.InputSurfaceFocus : UiTheme.InputSurface;
    }

    private Color GetBorderColor()
    {
        if (!Enabled)
            return UiTheme.DisabledText;
        return _edit.Focused || _hovered ? UiTheme.AccentBorder : UiTheme.InputBorder;
    }

    private float CutSize => Math.Max(4f, 6f * DeviceDpi / 96f);

    private int SpinWidth => Math.Max(18, (int)Math.Round(20f * DeviceDpi / 96f));

    private int SpinLeft => Math.Max(1, ClientSize.Width - 1 - SpinWidth);

    private void UpdateWindowRegion()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        HudGeometry.ApplyCutCornerRegion(this, CutSize);
    }

    /// <summary>
    /// Borderless edit child; it routes the mouse wheel to the numeric owner
    /// so scrolling over the text field changes the value instead of scrolling
    /// the page.
    /// </summary>
    private sealed class InnerEdit : TextBox
    {
        private const int WmMouseWheel = 0x020A;
        private readonly UiNumericUpDown _owner;

        public InnerEdit(UiNumericUpDown owner)
        {
            _owner = owner;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.ApplyDarkControlTheme(this, "DarkMode_CFD");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmMouseWheel)
            {
                var delta = unchecked((short)((long)m.WParam >> 16));
                _owner.HandleWheelDelta(delta);
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }
    }
}
