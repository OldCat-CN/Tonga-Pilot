using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD-styled ComboBox for both <see cref="ComboBoxStyle.DropDownList"/> and
/// editable <see cref="ComboBoxStyle.DropDown"/>. The native ComboBox paints
/// the closed field and drop-down button with system colors, so this control
/// keeps the native drop-down list, auto-complete and keyboard behavior but
/// paints the closed field, border and chevron with the launcher palette. A
/// window region removes the two cut corners so the parent page shows through.
/// </summary>
internal sealed class HudComboBox : ComboBox
{
    private const int WmPaint = 0x000F;
    private const int WmEraseBkgnd = 0x0014;
    private const int EmSetMargins = 0x00D3;
    private const int EcLeftMargin = 0x0001;
    private const int EcRightMargin = 0x0002;
    private const int EmGetSel = 0x00B0;
    private const int EmSetSel = 0x00B1;
    private const int RgnOr = 2;

    private bool _hovered;
    private IntPtr _regionHandle;
    private Size _regionSize;
    private float _regionCut;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        public int Size;
        public Rectangle ItemRect;
        public Rectangle ButtonRect;
        public int ButtonState;
        public IntPtr ComboHandle;
        public IntPtr EditHandle;
        public IntPtr ListHandle;
    }

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreatePolygonRgn(Point32[] points, int count, int mode);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool GetComboBoxInfo(IntPtr hWnd, ref ComboBoxInfo info);

    public HudComboBox()
    {
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 22;
        // Dialog controls are created after the main page theme pass. Register
        // the same owner-drawn dark list here so their drop-down items are
        // painted instead of appearing as empty system-color rows.
        UiTheme.ApplyComboBox(this);
        DpiChangedAfterParent += (_, _) =>
        {
            UpdateWindowRegion();
            UpdateEditMargins();
        };
        DropDown += (_, _) => ApplyDropDownListTheme();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateWindowRegion();
        UpdateEditMargins();
        ApplyDropDownListTheme();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateWindowRegion();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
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

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmEraseBkgnd)
        {
            m.Result = (IntPtr)1;
            return;
        }

        if (m.Msg == WmPaint)
        {
            PaintClosedField();
            ValidateRect(Handle, IntPtr.Zero);
            m.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref m);
    }

    private int TextInset => (int)Math.Round(12f * DeviceDpi / 96f);
    private int ChevronSpace => (int)Math.Round(22f * DeviceDpi / 96f);

    internal int RequiredItemWidth() => Items.Cast<object>()
        .Select(item => TextRenderer.MeasureText(item.ToString(), Font, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width)
        .DefaultIfEmpty().Max() + TextInset + ChevronSpace;

    private void PaintClosedField()
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        using var graphics = Graphics.FromHwnd(Handle);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = DeviceDpi / 96f;
        var surface = !Enabled
            ? UiTheme.InputDisabled
            : Focused ? UiTheme.InputSurfaceFocus : UiTheme.InputSurface;
        using (var background = new SolidBrush(surface))
            graphics.FillRectangle(background, bounds);

        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, bounds.Width - 1f), Math.Max(0, bounds.Height - 1f));
        var cut = Math.Max(6f, 8f * scale);
        using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
        var borderColor = !Enabled ? UiTheme.DisabledText
            : Focused || _hovered ? UiTheme.AccentBorder
            : UiTheme.InputBorder;
        using (var border = new Pen(borderColor, 1f))
            graphics.DrawPath(border, path);

        if (DropDownStyle == ComboBoxStyle.DropDownList)
        {
            // Editable fields are painted by the native child edit control;
            // only the fixed-list selector needs text drawn here.
            var textRect = new Rectangle(
                TextInset,
                0,
                Math.Max(0, bounds.Width - TextInset - ChevronSpace),
                bounds.Height);
            // Draw from the selected item instead of the native window text
            // so a fixed-list field immediately reflects a new display name
            // after a language switch.
            var displayText = SelectedItem?.ToString() ?? Text ?? string.Empty;
            TextRenderer.DrawText(
                graphics,
                displayText,
                Font,
                textRect,
                Enabled ? UiTheme.TextPrimary : UiTheme.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);
        }

        var centerX = bounds.Width - 13f * scale;
        var centerY = bounds.Height / 2f;
        var halfWidth = 4.5f * scale;
        var halfHeight = 2.5f * scale;
        using var chevron = new Pen(
            Enabled ? UiTheme.Accent : UiTheme.DisabledText,
            Math.Max(1.4f, 1.6f * scale));
        graphics.DrawLines(
            chevron,
            new[]
            {
                new PointF(centerX - halfWidth, centerY - halfHeight),
                new PointF(centerX, centerY + halfHeight),
                new PointF(centerX + halfWidth, centerY - halfHeight)
            });
    }

    private void ApplyDropDownListTheme()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(Handle, ref info) || info.ListHandle == IntPtr.Zero)
            return;

        // The closed field is owner-painted; the native drop-down list still
        // supplies scrolling and keyboard behavior. Theme its scrollbar dark so
        // the list does not fall back to the bright system scrollbar.
        UiTheme.ApplyDarkScrollBarTheme(info.ListHandle);
    }

    private float CutSize => Math.Max(6f, 8f * DeviceDpi / 96f);

    /// <summary>
    /// Clears an automatic whole-text selection on the native EDIT child.
    /// WinForms exposes selection through managed properties that do not always
    /// reflect the child's current range after autocomplete/drop-down focus
    /// changes, so read and clear it on the native edit as well. A collapsed
    /// caret at the end preserves normal typing and Ctrl+A.
    /// </summary>
    public void ClearEditSelection()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        if (DropDownStyle is not (ComboBoxStyle.DropDown or ComboBoxStyle.Simple))
            return;

        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(Handle, ref info) || info.EditHandle == IntPtr.Zero)
            return;

        var selection = SendMessage(info.EditHandle, EmGetSel, IntPtr.Zero, IntPtr.Zero).ToInt64();
        var start = (int)(selection & 0xFFFF);
        var end = (int)((selection >> 16) & 0xFFFF);
        var length = Text?.Length ?? 0;
        if (length <= 0 || start != 0 || end < length)
            return;

        SendMessage(info.EditHandle, EmSetSel, (IntPtr)length, (IntPtr)length);
    }

    /// <summary>
    /// Editable ComboBox styles host a native EDIT child. Give its text the
    /// same left inset as the fixed-list HUD field instead of letting it touch
    /// the cut-corner border.
    /// </summary>
    private void UpdateEditMargins()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        if (DropDownStyle is not (ComboBoxStyle.DropDown or ComboBoxStyle.Simple))
            return;

        var edit = FindWindowEx(Handle, IntPtr.Zero, "Edit", null);
        if (edit == IntPtr.Zero)
            return;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var left = (int)Math.Round(9f * scale);
        var right = (int)Math.Round(4f * scale);
        var margins = (IntPtr)((right << 16) | (left & 0xFFFF));
        SendMessage(edit, EmSetMargins, (IntPtr)(EcLeftMargin | EcRightMargin), margins);
    }

    private void UpdateWindowRegion()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        var width = ClientSize.Width;
        var height = ClientSize.Height;
        if (width <= 2 || height <= 2)
            return;

        var cut = Math.Min(CutSize, Math.Min(width, height) / 2f);
        if (_regionHandle == Handle && _regionSize.Width == width && _regionSize.Height == height &&
            Math.Abs(_regionCut - cut) < 0.01f)
        {
            return;
        }

        var c = (int)Math.Ceiling(cut);
        var points = new[]
        {
            new Point32 { X = c, Y = 0 },
            new Point32 { X = width, Y = 0 },
            new Point32 { X = width, Y = height - c },
            new Point32 { X = width - c, Y = height },
            new Point32 { X = 0, Y = height },
            new Point32 { X = 0, Y = c }
        };

        var region = CreatePolygonRgn(points, points.Length, RgnOr);
        if (region == IntPtr.Zero)
            return;

        // 重设区域时不要把整块控件立即同步重绘；延迟到消息队列中合并处理，
        // 避免连续拉伸时多次中间帧造成闪烁。
        if (SetWindowRgn(Handle, region, false) == 0)
        {
            DeleteObject(region);
            return;
        }

        _regionHandle = Handle;
        _regionSize = new Size(width, height);
        _regionCut = cut;
        Invalidate();
    }
}
