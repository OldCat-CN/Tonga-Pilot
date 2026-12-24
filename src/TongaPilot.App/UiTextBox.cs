using System;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD-framed text input. A native single-line or multi-line EDIT control is
/// hosted inside a borderless plate that paints the same cut-corner frame and
/// focus state as <see cref="HudComboBox"/>. This removes the bright Windows
/// edit border and lets the text area keep native editing, selection, cue
/// banner and scrolling behavior.
/// </summary>
internal sealed class UiTextBox : UserControl
{
    private readonly InnerTextBox _edit;
    private string _hintText = string.Empty;
    private bool _hovered;
    private bool _displayOnly;
    private bool _editLayoutDeferred;

    public UiTextBox()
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
        Size = new Size(160, UiTheme.InputHeight);
        MinimumSize = new Size(40, UiTheme.InputHeight);
        Padding = new Padding(0);
        Margin = new Padding(0);
        TabStop = false;
        Cursor = Cursors.IBeam;

        _edit = new InnerTextBox(this)
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.InputSurface,
            ForeColor = Color.White,
            TabStop = true,
            AutoSize = true
        };
        _edit.Enter += (_, _) =>
        {
            OnEditFocusChanged();
            DeferClearSelectAll();
        };
        _edit.Leave += (_, _) => OnEditFocusChanged();
        _edit.MouseEnter += (_, _) => SetHovered(true);
        _edit.MouseLeave += (_, _) => SetHovered(false);
        Controls.Add(_edit);
        UiInteractiveResize.Ended += OnInteractiveResizeEnded;

        FontChanged += (_, _) => ApplyFont();
        ForeColorChanged += (_, _) => ApplyForeColor();
        DpiChangedAfterParent += (_, _) =>
        {
            PerformLayout();
            Invalidate();
        };
    }

    /// <summary>
    /// Hint shown while the field is empty and unfocused. Only single-line
    /// fields are supported by the native cue banner.
    /// </summary>
    public string HintText
    {
        get => _hintText;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_hintText, value, StringComparison.Ordinal))
                return;
            _hintText = value;
            _edit.SetHintText(_hintText);
        }
    }

    [AllowNull]
    public override string Text
    {
        get => _edit.Text;
        set => _edit.Text = value ?? string.Empty;
    }

    public bool UseSystemPasswordChar
    {
        get => _edit.UseSystemPasswordChar;
        set => _edit.UseSystemPasswordChar = value;
    }

    public bool Multiline
    {
        get => _edit.Multiline;
        set
        {
            if (_edit.Multiline == value)
                return;
            _edit.Multiline = value;
            PerformLayout();
            Invalidate();
        }
    }

    public bool ReadOnly
    {
        get => _edit.ReadOnly;
        set => _edit.ReadOnly = value;
    }

    /// <summary>
    /// Marks a multiline text box as a read-only display surface: it forces
    /// native read-only input, leaves the Tab order, and keeps the plate in
    /// its normal surface/border colors so it does not look like an input.
    /// Mouse selection, copying and scrolling remain available.
    /// </summary>
    public bool DisplayOnly
    {
        get => _displayOnly;
        set
        {
            if (_displayOnly == value)
                return;
            _displayOnly = value;
            if (value)
                _edit.ReadOnly = true;
            _edit.TabStop = !value;
            RefreshEditColors();
            Invalidate();
        }
    }

    public bool AcceptsReturn
    {
        get => _edit.AcceptsReturn;
        set => _edit.AcceptsReturn = value;
    }

    public bool AcceptsTab
    {
        get => _edit.AcceptsTab;
        set => _edit.AcceptsTab = value;
    }

    public ScrollBars ScrollBars
    {
        get => _edit.ScrollBars;
        set => _edit.ScrollBars = value;
    }

    public bool WordWrap
    {
        get => _edit.WordWrap;
        set => _edit.WordWrap = value;
    }

    public int TextLength => _edit.TextLength;

    public int SelectionStart
    {
        get => _edit.SelectionStart;
        set => _edit.SelectionStart = value;
    }

    public void AppendText(string text) => _edit.AppendText(text);

    public void Clear() => _edit.Clear();

    public void SelectAll() => _edit.SelectAll();

    public new bool Focus() => _edit.Focus();

    public void ScrollToCaret() => _edit.ScrollToCaret();

    public new event EventHandler? TextChanged
    {
        add => _edit.TextChanged += value;
        remove => _edit.TextChanged -= value;
    }

    public new event KeyEventHandler? KeyDown
    {
        add => _edit.KeyDown += value;
        remove => _edit.KeyDown -= value;
    }

    public new event KeyPressEventHandler? KeyPress
    {
        add => _edit.KeyPress += value;
        remove => _edit.KeyPress -= value;
    }

    public new event EventHandler? Enter
    {
        add => _edit.Enter += value;
        remove => _edit.Enter -= value;
    }

    public new event EventHandler? Leave
    {
        add => _edit.Leave += value;
        remove => _edit.Leave -= value;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_edit is null || _edit.IsDisposed)
            return;

        // Resizing a wrapped multiline EDIT reflows all text and repaints its
        // scrollbar on every mouse tick. Keep the old child bounds while the
        // interactive resize loop is active and apply the final layout once.
        if (_edit.Multiline && UiInteractiveResize.IsActive)
        {
            _editLayoutDeferred = true;
            return;
        }

        _editLayoutDeferred = false;
        var scale = Math.Max(1f, DeviceDpi / 96f);
        var border = Math.Max(1, (int)Math.Round(1f * scale));
        var horizontal = _edit.Multiline
            ? (int)Math.Round(5f * scale)
            : (int)Math.Round(9f * scale);
        var vertical = _edit.Multiline ? Math.Max(1, (int)Math.Round(2f * scale)) : 0;
        var width = Math.Max(1, ClientSize.Width - border * 2 - horizontal * 2);
        var availableHeight = Math.Max(1, ClientSize.Height - border * 2 - vertical * 2);

        int height;
        int top;
        if (_edit.Multiline)
        {
            height = availableHeight;
            top = border + vertical;
        }
        else
        {
            height = Math.Min(availableHeight, Math.Max(1, _edit.PreferredHeight));
            top = border + vertical + Math.Max(0, (availableHeight - height) / 2);
        }

        var bounds = new Rectangle(border + horizontal, top, width, height);
        if (_edit.Bounds != bounds)
            _edit.Bounds = bounds;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Paint the transparent parent background instead of using a Win32 window
        // region. Regions had to be rebuilt on every resize tick, which made the
        // many text fields visibly stutter while the window was stretched.
        base.OnPaintBackground(e);

        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = DeviceDpi / 96f;
        var rect = new RectangleF(0.5f, 0.5f, bounds.Width - 1f, bounds.Height - 1f);
        var cut = Math.Max(4f, 6f * scale);
        using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
        using (var fill = new SolidBrush(GetSurfaceColor()))
            g.FillPath(fill, path);

        using var border = new Pen(GetBorderColor(), 1f);
        g.DrawPath(border, path);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        RefreshEditColors();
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

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(false);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
            _edit.Focus();
    }

    private void OnInteractiveResizeEnded(object? sender, EventArgs e)
    {
        if (!IsDisposed && _editLayoutDeferred)
            PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            UiInteractiveResize.Ended -= OnInteractiveResizeEnded;
        base.Dispose(disposing);
    }

    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered)
            return;
        _hovered = hovered;
        Invalidate();
    }

    /// <summary>
    /// Windows edit controls select their whole content when focus enters by
    /// keyboard or programmatically. Keep that away from the default focus
    /// state: collapse a whole-text selection to a caret at the end, matching
    /// the ComboBox behavior. Explicit Ctrl+A still selects everything.
    /// </summary>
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

    private void OnEditFocusChanged()
    {
        RefreshEditColors();
        Invalidate();
    }

    /// <summary>
    /// The dark scrollbar theme is applied to the EDIT window so multi-line
    /// fields use dark system scrollbars. Applying it also resets the edit
    /// colors to system dark-mode values, so the explicit HUD colors must be
    /// written again afterwards.
    /// </summary>
    private void RefreshEditColors()
    {
        _edit.BackColor = _edit.Focused && !_displayOnly
            ? UiTheme.InputSurfaceFocus
            : (Enabled ? UiTheme.InputSurface : UiTheme.InputDisabled);
        _edit.ForeColor = Enabled ? ForeColor : UiTheme.DisabledText;
    }

    private void ApplyFont()
    {
        if (_edit is null)
            return;
        _edit.Font = Font;
        PerformLayout();
    }

    private void ApplyForeColor()
    {
        if (_edit is null)
            return;
        _edit.ForeColor = Enabled ? ForeColor : UiTheme.DisabledText;
    }

    private Color GetSurfaceColor()
    {
        if (!Enabled)
            return UiTheme.InputDisabled;
        return _edit.Focused && !_displayOnly ? UiTheme.InputSurfaceFocus : UiTheme.InputSurface;
    }

    private Color GetBorderColor()
    {
        if (!Enabled)
            return UiTheme.DisabledText;
        return !_displayOnly && (_edit.Focused || _hovered) ? UiTheme.AccentBorder : UiTheme.InputBorder;
    }

    /// <summary>
    /// Borderless native edit child. It keeps the cue banner and the native
    /// scrollbars (dark themed where supported) while the parent paints the
    /// HUD plate around it.
    /// </summary>
    private sealed class InnerTextBox : TextBox
    {
        private const int EmSetCueBanner = 0x1501;
        private readonly UiTextBox _owner;
        private string _hintText = string.Empty;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public InnerTextBox(UiTextBox owner)
        {
            _owner = owner;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.ApplyDarkControlTheme(this, "DarkMode_CFD");
            ApplyHintText();
            _owner.RefreshEditColors();

            if (!Multiline || ScrollBars == ScrollBars.None)
                return;

            // Applying the Explorer theme to a freshly created EDIT window is
            // undone by the control's own theme update. Re-apply it after the
            // handle is live, then restore the HUD edit colors; the two-step
            // order is what keeps white text and dark scrollbars. Multiline
            // edits deliberately use the no-sub-ID form: the "ScrollBar"
            // sub-ID variant drops the shifted text on partial scrolls and
            // only paints the newly exposed strip.
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || !IsHandleCreated)
                        return;
                    UiTheme.ApplyDarkEditTheme(this);
                    _owner.RefreshEditColors();
                }));
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void SetHintText(string text)
        {
            _hintText = text;
            ApplyHintText();
        }

        private void ApplyHintText()
        {
            if (IsDisposed || !IsHandleCreated)
                return;

            // wParam = 0 mirrors PlaceholderText: hide the cue while focused.
            SendMessage(Handle, EmSetCueBanner, IntPtr.Zero, _hintText);
        }
    }
}
