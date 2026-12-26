using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

internal sealed record RotationPreviewEntry(string Map, string Mode, int Rounds);

/// <summary>
/// Paints the "next map" card and the rest of the rotation queue using the
/// same embedded BFV thumbnails as the server lists. The control is hosted in
/// an auto-scrolling panel and sizes itself to the parsed queue.
/// </summary>
internal sealed class RotationPreviewControl : Control
{
    private IReadOnlyList<RotationPreviewEntry> _entries = Array.Empty<RotationPreviewEntry>();
    private bool _hasText;
    private bool _valid = true;
    private bool _initialized;
    private int _invalidLine;

    public RotationPreviewControl()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Dock = DockStyle.Top;
        Margin = new Padding(0);
        TabStop = false;
    }

    public void ShowEmpty()
    {
        if (_initialized && _valid && !_hasText && _entries.Count == 0)
            return;

        _initialized = true;
        _entries = Array.Empty<RotationPreviewEntry>();
        _hasText = false;
        _valid = true;
        UpdateHeight();
        Invalidate();
    }

    public void ShowInvalid(int lineNumber)
    {
        if (_initialized && !_valid && _invalidLine == lineNumber && _entries.Count == 0)
            return;

        _initialized = true;
        _entries = Array.Empty<RotationPreviewEntry>();
        _hasText = true;
        _valid = false;
        _invalidLine = lineNumber;
        UpdateHeight();
        Invalidate();
    }

    public void ShowEntries(IReadOnlyList<RotationPreviewEntry> entries)
    {
        var wanted = entries ?? Array.Empty<RotationPreviewEntry>();
        if (_initialized && _valid && _hasText && EntriesEqual(_entries, wanted))
            return;

        _initialized = true;
        _entries = wanted;
        _hasText = _entries.Count > 0;
        _valid = true;
        UpdateHeight();
        Invalidate();
    }

    private static bool EntriesEqual(
        IReadOnlyList<RotationPreviewEntry> left,
        IReadOnlyList<RotationPreviewEntry> right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left.Count != right.Count)
            return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (!Equals(left[i], right[i]))
                return false;
        }

        return true;
    }

    public void RefreshLanguage()
    {
        Invalidate();
    }

    /// <summary>
    /// Builds the same map tiles that <see cref="OnPaint"/> would request, so
    /// the first paint of a hidden page does not decode and resize them.
    /// </summary>
    internal void PrewarmTiles()
    {
        var requests = new List<MapThumbnailCache.TileRequest>();
        CollectTileRequests(requests);
        foreach (var request in requests)
            MapThumbnailCache.GetTile(request.MapPath, request.Width, request.Height);
    }

    /// <summary>
    /// Adds the exact tile sizes OnPaint will request. The shell uses this for
    /// an off-thread prewarm after a DPI or page-layout change.
    /// </summary>
    internal void CollectTileRequests(ICollection<MapThumbnailCache.TileRequest> requests)
    {
        if (!_valid || _entries.Count == 0 || ClientSize.Width <= 0)
            return;

        var scale = UiScale;
        var pad = 4f * scale;
        var nextCardWidth = Math.Max(10f, ClientSize.Width - pad * 2f);
        var tileHeight = 104f * scale;
        var tileWidth = Math.Min(nextCardWidth * 0.42f, tileHeight * 16f / 9f);
        requests.Add(new MapThumbnailCache.TileRequest(
            _entries[0].Map,
            Math.Max(2, (int)Math.Round(tileWidth)),
            Math.Max(2, (int)Math.Round(tileHeight))));

        var rowTileHeight = 66f * scale;
        var rowTileWidth = rowTileHeight * 16f / 9f;
        for (var i = 1; i < _entries.Count; i++)
        {
            requests.Add(new MapThumbnailCache.TileRequest(
                _entries[i].Map,
                Math.Max(2, (int)Math.Round(rowTileWidth)),
                Math.Max(2, (int)Math.Round(rowTileHeight))));
        }
    }

    private float UiScale => Math.Max(1f, DeviceDpi / 96f);

    private void UpdateHeight()
    {
        var scale = UiScale;
        var wanted = !_valid || _entries.Count == 0
            ? Math.Max(1, (int)Math.Round(148f * scale))
            : Math.Max(1, (int)Math.Round((8f + 24f + 136f + 12f + 24f + _entries.Count * 84f + 8f) * scale));
        if (Height != wanted)
            Height = wanted;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateHeight();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;

        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = UiScale;
        var pad = 4f * scale;

        if (!_valid)
        {
            DrawNotice(graphics, scale, pad,
                Loc.F("轮换格式无效：第 {0} 行。修正后这里会显示即将开始的地图和轮转队列。", _invalidLine));
            return;
        }

        if (!_hasText || _entries.Count == 0)
        {
            DrawNotice(graphics, scale, pad,
                Loc.T("添加轮换条目后，这里会显示下一张地图的缩略图和完整轮转队列。"));
            return;
        }

        var y = 8f * scale;
        DrawSectionHeading(graphics, pad, y,
            Loc.T("下一张地图"), Loc.F("{0} 项轮转", _entries.Count));
        y += 24f * scale;

        var next = _entries[0];
        var nextCard = new RectangleF(pad, y, Math.Max(10f, ClientSize.Width - pad * 2f), 136f * scale);
        DrawCardBackground(graphics, nextCard, scale);
        var tileHeight = 104f * scale;
        var tileWidth = Math.Min(nextCard.Width * 0.42f, tileHeight * 16f / 9f);
        var tile = MapThumbnailCache.GetTile(next.Map, Math.Max(2, (int)Math.Round(tileWidth)), Math.Max(2, (int)Math.Round(tileHeight)));
        graphics.DrawImageUnscaled(tile, (int)Math.Round(nextCard.Left + 14f * scale), (int)Math.Round(nextCard.Top + (nextCard.Height - tileHeight) / 2f));

        var textLeft = nextCard.Left + 14f * scale + tileWidth + 14f * scale;
        var textWidth = Math.Max(0f, nextCard.Right - 14f * scale - textLeft);
        if (textWidth > 20f * scale)
        {
            var textRect = new RectangleF(textLeft, nextCard.Top + 18f * scale, textWidth, nextCard.Height - 30f * scale);
            TextRenderer.DrawText(graphics, MapCatalog.DisplayName(next.Map),
                UiTheme.SectionFont, ToRectangle(textRect), UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var modeLine = Loc.F("{0}  ·  {1} 回合", MapCatalog.ModeDisplayName(next.Mode), next.Rounds);
            TextRenderer.DrawText(graphics, modeLine,
                UiTheme.BodyFont, ToRectangle(new RectangleF(textRect.Left, textRect.Top + 28f * scale, textWidth, 24f * scale)),
                UiTheme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, next.Map,
                UiTheme.TechFont, ToRectangle(new RectangleF(textRect.Left, textRect.Top + 54f * scale, textWidth, 40f * scale)),
                UiTheme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        y += nextCard.Height + 12f * scale;
        DrawSectionHeading(graphics, pad, y,
            Loc.T("轮转队列"), Loc.F("{0} 项后续", _entries.Count - 1));
        y += 24f * scale;

        for (var i = 1; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var row = new RectangleF(pad, y, Math.Max(10f, ClientSize.Width - pad * 2f), 84f * scale);
            DrawRowBackground(graphics, row, i % 2 == 0);
            var indexText = (i + 1).ToString();
            TextRenderer.DrawText(graphics, indexText,
                UiTheme.TechBoldFont,
                ToRectangle(new RectangleF(row.Left + 8f * scale, row.Top, 24f * scale, row.Height)),
                UiTheme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            var rowTileHeight = 66f * scale;
            var rowTileWidth = rowTileHeight * 16f / 9f;
            var rowTile = MapThumbnailCache.GetTile(entry.Map, Math.Max(2, (int)Math.Round(rowTileWidth)), Math.Max(2, (int)Math.Round(rowTileHeight)));
            graphics.DrawImageUnscaled(rowTile,
                (int)Math.Round(row.Left + 34f * scale),
                (int)Math.Round(row.Top + (row.Height - rowTileHeight) / 2f));

            var rowTextLeft = row.Left + 34f * scale + rowTileWidth + 12f * scale;
            var rowTextWidth = Math.Max(0f, row.Right - 10f * scale - rowTextLeft);
            if (rowTextWidth > 20f * scale)
            {
                TextRenderer.DrawText(graphics, MapCatalog.DisplayName(entry.Map),
                    UiTheme.SectionFont,
                    ToRectangle(new RectangleF(rowTextLeft, row.Top + 14f * scale, rowTextWidth, 26f * scale)),
                    UiTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                var detail = Loc.F("{0}  ·  {1} 回合", MapCatalog.ModeDisplayName(entry.Mode), entry.Rounds);
                TextRenderer.DrawText(graphics, detail,
                    UiTheme.BodyFont,
                    ToRectangle(new RectangleF(rowTextLeft, row.Top + 42f * scale, rowTextWidth, 24f * scale)),
                    UiTheme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            y += 84f * scale;
        }
    }

    private void DrawNotice(Graphics graphics, float scale, float pad, string text)
    {
        var bounds = new RectangleF(pad, 12f * scale, Math.Max(10f, ClientSize.Width - pad * 2f), 118f * scale);
        DrawCardBackground(graphics, bounds, scale);
        TextRenderer.DrawText(graphics, text,
            UiTheme.BodyFont,
            ToRectangle(RectangleF.Inflate(bounds, -14f * scale, -14f * scale)),
            UiTheme.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    private void DrawSectionHeading(Graphics graphics, float x, float y, string title, string detail)
    {
        TextRenderer.DrawText(graphics, title,
            UiTheme.TechBoldFont,
            ToRectangle(new RectangleF(x, y, ClientSize.Width * 0.5f, 22f * UiScale)),
            UiTheme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(graphics, detail,
            UiTheme.TechFont,
            ToRectangle(new RectangleF(ClientSize.Width * 0.5f, y, ClientSize.Width * 0.5f - x - 2f, 22f * UiScale)),
            UiTheme.TextMuted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static void DrawCardBackground(Graphics graphics, RectangleF bounds, float scale)
    {
        var cut = Math.Max(8f, 12f * scale);
        using var path = HudGeometry.CutCornerPath(bounds, cut, topLeft: true, bottomRight: true);
        using var fill = new SolidBrush(Color.FromArgb(190, UiTheme.InputSurface));
        using var border = new Pen(Color.FromArgb(120, UiTheme.AccentBorder), 1f);
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
    }

    private static void DrawRowBackground(Graphics graphics, RectangleF bounds, bool alternate)
    {
        using var fill = new SolidBrush(alternate ? UiTheme.RowAlternate : UiTheme.InputSurface);
        graphics.FillRectangle(fill, bounds);
        using var line = new Pen(Color.FromArgb(34, UiTheme.Accent), 1f);
        graphics.DrawLine(line, bounds.Left, bounds.Bottom - 1f, bounds.Right, bounds.Bottom - 1f);
    }

    private static Rectangle ToRectangle(RectangleF bounds)
    {
        return new Rectangle(
            (int)Math.Floor(bounds.X),
            (int)Math.Floor(bounds.Y),
            Math.Max(1, (int)Math.Ceiling(bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(bounds.Height)));
    }
}
