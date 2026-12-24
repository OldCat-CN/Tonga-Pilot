using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A percentage slider with integer snapping and explicit range labels. Ticket
/// count uses the original 0-300 % range; BFV's official round-time choices
/// extend to 500 %. Ticket count 0 means UNLIMITED. The track itself is custom
/// drawn so it follows the HUD theme instead of using the light native
/// TrackBar.
/// </summary>
internal sealed class UiSnapSlider : UserControl
{
    private readonly HudSliderTrack _track;
    private readonly Label _valueLabel;
    private readonly int _minimum;
    private readonly int _maximum;
    private readonly string _suffix;
    private readonly bool _unlimitedAtZero;
    private readonly Func<int, string>? _formatter;
    private Label _minLabel = null!;
    private Label _maxLabel = null!;
    public string? ValueTextOverride { get; set; }

    public UiSnapSlider(int minimum, int maximum, int step, string suffix, bool unlimitedAtZero = false,
        Func<int, string>? formatter = null)
    {
        if (minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        if (step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step));

        _minimum = minimum;
        _maximum = maximum;
        _suffix = suffix;
        _unlimitedAtZero = unlimitedAtZero;
        _formatter = formatter;

        BackColor = Color.Transparent;
        Dock = DockStyle.Fill;
        AutoSize = false;
        Height = 64;
        MinimumSize = new Size(220, 64);
        Margin = new Padding(0, 2, 0, 4);
        AutoScaleMode = AutoScaleMode.Inherit;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));

        _track = new HudSliderTrack(minimum, maximum, step)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 6, 0)
        };
        layout.Controls.Add(_track, 0, 0);

        _valueLabel = new Label
        {
            TextAlign = ContentAlignment.MiddleRight,
            AutoSize = false,
            Width = 88,
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.BodyFont,
            Margin = new Padding(4, 0, 0, 0)
        };
        layout.Controls.Add(_valueLabel, 1, 0);

        var range = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        range.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        range.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var minLabel = _minLabel = new Label
        {
            Text = Format(minimum),
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Font = UiTheme.TechFont,
            Margin = new Padding(0)
        };
        var maxLabel = _maxLabel = new Label
        {
            Text = Format(maximum),
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Font = UiTheme.TechFont,
            Margin = new Padding(0)
        };
        if (minimum != 0 || formatter is not null)
            range.Controls.Add(minLabel, 0, 0);
        range.Controls.Add(maxLabel, 1, 0);
        layout.Controls.Add(range, 0, 1);
        layout.SetColumnSpan(range, 2);

        Controls.Add(layout);

        _track.ValueChanged += (_, _) =>
        {
            UpdateValueLabel();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        };
        UpdateValueLabel();
    }

    public event EventHandler? ValueChanged;

    public int Value
    {
        get => _track.Value;
        set => _track.Value = value;
    }

    private void UpdateValueLabel()
    {
        var value = _track.Value;
        if (_unlimitedAtZero && value == 0)
        {
            _valueLabel.Tag = "无限制";
            _valueLabel.Text = Loc.T("无限制");
        }
        else
        {
            _valueLabel.Tag = null;
            _valueLabel.Text = ValueTextOverride ?? Format(value);
        }
    }

    public void RefreshValueText()
    {
        UpdateValueLabel();
        _minLabel.Text = Format(_minimum);
        _maxLabel.Text = Format(_maximum);
    }

    private string Format(int value) => _formatter?.Invoke(value) ?? value.ToString(CultureInfo.InvariantCulture) + _suffix;
}

/// <summary>
/// Minimal HUD track control. It supports mouse dragging, wheel and keyboard
/// steps, and snaps to the configured step before raising ValueChanged.
/// </summary>
internal sealed class HudSliderTrack : Control
{
    private readonly int _minimum;
    private readonly int _maximum;
    private readonly int _step;
    private int _value;
    private bool _dragging;

    public HudSliderTrack(int minimum, int maximum, int step)
    {
        if (minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        if (step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step));

        _minimum = minimum;
        _maximum = maximum;
        _step = step;
        _value = minimum;

        SetStyle(ControlStyles.UserPaint |
                 ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        Cursor = Cursors.Hand;
    }

    public event EventHandler? ValueChanged;

    public int Value
    {
        get => _value;
        set
        {
            var snapped = Snap(value);
            if (_value == snapped)
                return;

            _value = snapped;
            if (IsHandleCreated)
                Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        return key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or
            Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown ||
            base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var next = e.KeyCode switch
        {
            Keys.Left or Keys.Down => _value - _step,
            Keys.Right or Keys.Up => _value + _step,
            Keys.PageDown => _value - _step * 3,
            Keys.PageUp => _value + _step * 3,
            Keys.Home => _minimum,
            Keys.End => _maximum,
            _ => _value
        };

        if (next != _value)
        {
            Value = next;
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            _dragging = true;
            Capture = true;
            SetFromPoint(e.X);
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
            SetFromPoint(e.X);

        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
        }

        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
            _dragging = false;

        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (e.Delta != 0)
        {
            Value = _value + Math.Sign(e.Delta) * _step;
            base.OnMouseWheel(e);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var inset = 10f * scale;
        var left = inset;
        var right = Math.Max(left, ClientSize.Width - inset);
        var centerY = ClientSize.Height / 2f;
        var ratio = _maximum > _minimum
            ? (_value - _minimum) / (double)(_maximum - _minimum)
            : 0d;
        var thumbX = left + (float)((right - left) * ratio);
        var thumbRadius = 6f * scale;
        var trackWidth = 4f * scale;

        var baseColor = Enabled
            ? Color.FromArgb(90, UiTheme.CardBorder)
            : Color.FromArgb(50, UiTheme.TextMuted);
        var fillColor = Enabled ? UiTheme.Accent : UiTheme.TextMuted;
        var thumbColor = Enabled ? UiTheme.AccentHover : UiTheme.TextMuted;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var basePen = new Pen(baseColor, trackWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            e.Graphics.DrawLine(basePen, left, centerY, right, centerY);
        }

        if (thumbX > left)
        {
            using var fillPen = new Pen(fillColor, trackWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawLine(fillPen, left, centerY, thumbX, centerY);
        }

        using (var thumbBrush = new SolidBrush(thumbColor))
        {
            e.Graphics.FillEllipse(
                thumbBrush,
                thumbX - thumbRadius,
                centerY - thumbRadius,
                thumbRadius * 2f,
                thumbRadius * 2f);
        }

        if (Focused)
        {
            using var focusPen = new Pen(UiTheme.AccentHover, 1.5f * scale);
            var ring = thumbRadius + 3f * scale;
            e.Graphics.DrawEllipse(
                focusPen,
                thumbX - ring,
                centerY - ring,
                ring * 2f,
                ring * 2f);
        }
    }

    private void SetFromPoint(int x)
    {
        var scale = Math.Max(1f, DeviceDpi / 96f);
        var inset = 10f * scale;
        var left = inset;
        var right = Math.Max(left, ClientSize.Width - inset);
        var span = Math.Max(1f, right - left);
        var ratio = Math.Clamp((x - left) / span, 0f, 1f);
        Value = _minimum + (int)Math.Round(
            ratio * (_maximum - _minimum),
            MidpointRounding.AwayFromZero);
    }

    private int Snap(int value)
    {
        if (value <= _minimum)
            return _minimum;
        if (value >= _maximum)
            return _maximum;

        var steps = (int)Math.Round(
            (value - _minimum) / (double)_step,
            MidpointRounding.AwayFromZero);
        return Math.Min(_maximum, Math.Max(_minimum, _minimum + steps * _step));
    }
}
