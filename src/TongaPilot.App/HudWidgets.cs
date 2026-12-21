using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Small HUD geometry helpers. The launcher deliberately uses angular cut
/// corners and 1px brackets instead of rounded, filled panels so the global
/// background stays visible between interface elements.
/// </summary>
internal static class HudGeometry
{
    public static GraphicsPath CutCornerPath(
        RectangleF rect,
        float cut,
        bool topLeft = true,
        bool topRight = false,
        bool bottomRight = true,
        bool bottomLeft = false)
    {
        var path = new GraphicsPath();
        cut = Math.Max(0f, Math.Min(cut, Math.Min(rect.Width, rect.Height) / 2f));
        if (cut <= 0f)
        {
            path.AddRectangle(rect);
            return path;
        }

        var left = rect.Left;
        var top = rect.Top;
        var right = rect.Right;
        var bottom = rect.Bottom;

        path.StartFigure();
        if (topLeft)
        {
            path.AddLine(left + cut, top, left, top + cut);
            path.AddLine(left, top + cut, left, bottom - (bottomLeft ? cut : 0f));
        }
        else
        {
            path.AddLine(left, top, left, bottom - (bottomLeft ? cut : 0f));
        }

        if (bottomLeft)
        {
            path.AddLine(left, bottom - cut, left + cut, bottom);
            path.AddLine(left + cut, bottom, right - (bottomRight ? cut : 0f), bottom);
        }
        else
        {
            path.AddLine(left, bottom, right - (bottomRight ? cut : 0f), bottom);
        }

        if (bottomRight)
        {
            path.AddLine(right - cut, bottom, right, bottom - cut);
            path.AddLine(right, bottom - cut, right, top + (topRight ? cut : 0f));
        }
        else
        {
            path.AddLine(right, bottom, right, top + (topRight ? cut : 0f));
        }

        if (topRight)
        {
            path.AddLine(right, top + cut, right - cut, top);
            path.AddLine(right - cut, top, left + (topLeft ? cut : 0f), top);
        }
        else
        {
            path.AddLine(right, top, left + (topLeft ? cut : 0f), top);
        }

        path.CloseFigure();
        return path;
    }

    public static void DrawCornerBrackets(
        Graphics graphics,
        RectangleF rect,
        Color color,
        float length,
        bool topLeft = false,
        bool topRight = true,
        bool bottomLeft = true,
        bool bottomRight = false)
    {
        using var pen = new Pen(color, 1f) { Alignment = PenAlignment.Inset };
        if (topLeft)
        {
            graphics.DrawLine(pen, rect.Left, rect.Top, rect.Left + length, rect.Top);
            graphics.DrawLine(pen, rect.Left, rect.Top, rect.Left, rect.Top + length);
        }
        if (topRight)
        {
            graphics.DrawLine(pen, rect.Right - length, rect.Top, rect.Right, rect.Top);
            graphics.DrawLine(pen, rect.Right, rect.Top, rect.Right, rect.Top + length);
        }
        if (bottomLeft)
        {
            graphics.DrawLine(pen, rect.Left, rect.Bottom, rect.Left + length, rect.Bottom);
            graphics.DrawLine(pen, rect.Left, rect.Bottom - length, rect.Left, rect.Bottom);
        }
        if (bottomRight)
        {
            graphics.DrawLine(pen, rect.Right - length, rect.Bottom, rect.Right, rect.Bottom);
            graphics.DrawLine(pen, rect.Right, rect.Bottom - length, rect.Right, rect.Bottom);
        }
    }

    public static void DrawEdgeTicks(
        Graphics graphics,
        RectangleF rect,
        Color color,
        int count,
        float length)
    {
        if (count <= 0)
            return;

        using var pen = new Pen(color, 1f);
        for (var i = 1; i <= count; i++)
        {
            var x = rect.Left + rect.Width * i / (count + 1f);
            var y = rect.Top;
            graphics.DrawLine(pen, (float)Math.Round(x) + 0.5f, y, (float)Math.Round(x) + 0.5f, y + length);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RegionPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreatePolygonRgn(RegionPoint[] points, int count, int mode);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>
    /// Clips a control window to the HUD cut-corner field shape so the two
    /// chamfered corners show the page background instead of an opaque square.
    /// The window region is owned by Windows after a successful call.
    /// </summary>
    public static void ApplyCutCornerRegion(Control control, float cut)
    {
        if (control is null || control.IsDisposed || !control.IsHandleCreated)
            return;

        var width = control.Width;
        var height = control.Height;
        if (width <= 4 || height <= 4)
            return;

        var size = Math.Max(0f, Math.Min(cut, Math.Min(width, height) / 2f));
        if (size <= 0f)
            return;

        var c = (int)Math.Ceiling(size);
        var points = new[]
        {
            new RegionPoint { X = c, Y = 0 },
            new RegionPoint { X = width, Y = 0 },
            new RegionPoint { X = width, Y = height - c },
            new RegionPoint { X = width - c, Y = height },
            new RegionPoint { X = 0, Y = height },
            new RegionPoint { X = 0, Y = c }
        };

        var region = CreatePolygonRgn(points, points.Length, 2);
        if (region == IntPtr.Zero)
            return;

        if (SetWindowRgn(control.Handle, region, true) == 0)
            DeleteObject(region);
    }
}

/// <summary>
/// A 1px HUD rule with a brighter leading segment and edge notches. Used to
/// separate headings from controls without adding opaque horizontal bars.
/// </summary>
internal sealed class HudDivider : Control
{
    public HudDivider()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Height = 14;
        Margin = new Padding(0, 4, 0, 8);
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        var scale = DeviceDpi / 96f;
        var y = Math.Max(1, ClientSize.Height / 2);
        var accentLength = Math.Min(ClientSize.Width, (int)Math.Round(88f * scale));

        using var dim = new Pen(Color.FromArgb(90, UiTheme.CardBorder), 1f);
        using var bright = new Pen(UiTheme.Accent, 1f);
        g.DrawLine(dim, 0, y, ClientSize.Width, y);
        g.DrawLine(bright, 0, y, accentLength, y);

        var notch = (int)Math.Round(6f * scale);
        if (ClientSize.Width > accentLength + notch * 2)
        {
            var x = accentLength + notch;
            g.DrawLine(bright, x, y - notch / 2, x + notch / 2, y);
            g.DrawLine(bright, x + notch / 2, y, x, y + notch / 2);
        }

        using var tail = new Pen(Color.FromArgb(120, UiTheme.HoloBlue), 1f);
        var tailStart = Math.Max(accentLength + notch * 3, ClientSize.Width - (int)Math.Round(48f * scale));
        if (tailStart < ClientSize.Width)
            g.DrawLine(tail, tailStart, y, ClientSize.Width, y);
    }
}
