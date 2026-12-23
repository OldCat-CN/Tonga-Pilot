using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Icon-only GitHub repository link. The embedded Octocat mark is rendered
/// white for the dark HUD background and stays out of the release directory.
/// </summary>
internal sealed class GitHubLink : Control
{
    public const string RepositoryUrl = "https://github.com/OldCat-CN/Tonga-Pilot";
    private const string IconResourceName = "TongaPilot.GitHubMark.png";

    private readonly Image? _icon;
    private readonly ToolTip _toolTip = new();
    private bool _hovered;

    public GitHubLink()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Size = new Size(18, 18);
        MinimumSize = new Size(18, 18);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = "GitHub";
        AccessibleRole = AccessibleRole.Link;
        _icon = LoadIcon();
        _toolTip.SetToolTip(this, "GitHub");
    }

    public event EventHandler? RepositoryClicked;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaintBackground(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var bounds = ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var focusBounds = new RectangleF(0.5f, 0.5f, bounds.Width - 1f, bounds.Height - 1f);
        if (focusBounds.Width > 2f && focusBounds.Height > 2f && (_hovered || Focused))
        {
            using var path = HudGeometry.CutCornerPath(focusBounds, 4f, topLeft: true, bottomRight: true);
            using var fill = new SolidBrush(Color.FromArgb(_hovered ? 36 : 18, UiTheme.Accent));
            g.FillPath(fill, path);
            using var border = new Pen(Color.FromArgb(_hovered ? 190 : 110, UiTheme.Accent), 1f);
            g.DrawPath(border, path);
        }

        if (_icon is not null)
            g.DrawImage(_icon, bounds);

        if (Focused && ShowFocusCues && focusBounds.Width > 2f)
        {
            using var path = HudGeometry.CutCornerPath(focusBounds, 4f, topLeft: true, bottomRight: true);
            using var focus = new Pen(UiTheme.FocusRing, 1f) { DashStyle = DashStyle.Dot };
            g.DrawPath(focus, path);
        }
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

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            OnClick(EventArgs.Empty);
        }
        base.OnKeyDown(e);
    }

    protected override void OnClick(EventArgs e)
    {
        RepositoryClicked?.Invoke(this, EventArgs.Empty);
        base.OnClick(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            _icon?.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Image? LoadIcon()
    {
        try
        {
            using var stream = typeof(GitHubLink).Assembly.GetManifestResourceStream(IconResourceName);
            if (stream is null)
                return null;

            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            return new Bitmap(image);
        }
        catch
        {
            // Keep the control usable even if the optional mark cannot load.
            return null;
        }
    }
}
