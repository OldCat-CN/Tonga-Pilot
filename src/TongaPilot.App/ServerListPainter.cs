using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Shared owner-draw painting for the online and LAN server lists. Column 0 is
/// the thumbnail/title cell, column 1 map and mode, column 2 status badges,
/// column 3 the player count, column 4 approximate latency and, when present,
/// column 5 the server-reported NAT signal.
/// </summary>
internal static class ServerListPainter
{
    public const int RowHeightLogical = 64;
    public const int ThumbnailHeightLogical = 45;
    public const int MapColumnLogicalWidth = 250;
    public const int StatusColumnLogicalWidth = 205;
    public const int PlayersColumnLogicalWidth = 94;
    public const int LatencyColumnLogicalWidth = 88;
    public const int NatColumnLogicalWidth = 76;
    public const int MinRoomColumnLogicalWidth = 280;

    private static readonly SolidBrush RowBrush = new(UiTheme.InputSurface);
    private static readonly SolidBrush AlternateRowBrush = new(UiTheme.RowAlternate);
    private static readonly SolidBrush SelectedRowBrush = new(UiTheme.SelectionBack);
    private static readonly Pen RowSeparatorPen = new(Color.FromArgb(42, UiTheme.Accent), 1f);
    private static readonly Pen CellSeparatorPen = new(Color.FromArgb(24, UiTheme.Accent), 1f);
    private static readonly Dictionary<Color, SolidBrush> CachedBrushes = new();
    private static readonly Dictionary<Color, Pen> CachedPens = new();

    public static int GetRowHeight(Control control)
    {
        var scale = Math.Max(1.0, control.DeviceDpi / 96.0);
        return Math.Max(1, (int)Math.Round(RowHeightLogical * scale));
    }

    public static void ApplyListLayout(HudRichListView list)
    {
        if (list is null || list.IsDisposed)
            return;

        var scale = Math.Max(1.0, list.DeviceDpi / 96.0);
        var mapWidth = (int)Math.Round(MapColumnLogicalWidth * scale);
        var statusWidth = (int)Math.Round(StatusColumnLogicalWidth * scale);
        var playersWidth = (int)Math.Round(PlayersColumnLogicalWidth * scale);
        var latencyWidth = (int)Math.Round(LatencyColumnLogicalWidth * scale);
        var natWidth = (int)Math.Round(NatColumnLogicalWidth * scale);
        var minimumRoomWidth = (int)Math.Round(MinRoomColumnLogicalWidth * scale);
        // UiTheme appends an empty header filler column to every details list.
        // It is not a data column: counting it would make the five-column LAN
        // list look like it has a NAT column and reserve one at the right edge.
        var dataColumnCount = UiTheme.GetListViewDataColumnCount(list);
        var fixedWidth = mapWidth + statusWidth + playersWidth;
        var widths = new List<int> { 0, mapWidth, statusWidth, playersWidth };
        if (dataColumnCount >= 5)
        {
            fixedWidth += latencyWidth;
            widths.Add(latencyWidth);
        }
        if (dataColumnCount >= 6)
        {
            fixedWidth += natWidth;
            widths.Add(natWidth);
        }
        widths[0] = Math.Max(minimumRoomWidth, list.ClientSize.Width - fixedWidth);
        var count = Math.Min(dataColumnCount, widths.Count);
        for (var i = 0; i < count; i++)
            list.Columns[i].Width = widths[i];
        list.ApplyRowHeight(GetRowHeight(list));
        UiTheme.RefreshListViewHeaderFiller(list);
        list.Invalidate();
    }

    public static void PaintItem(DrawListViewItemEventArgs e, ServerRowPresentation? row)
    {
        var background = GetRowBackground(e.Item, e.ItemIndex);
        e.Graphics.FillRectangle(background, e.Bounds);
        e.Graphics.DrawLine(
            RowSeparatorPen,
            e.Bounds.Left,
            e.Bounds.Bottom - 1,
            e.Bounds.Right,
            e.Bounds.Bottom - 1);
    }

    public static void PaintSubItem(DrawListViewSubItemEventArgs e, ServerRowPresentation? row)
    {
        var graphics = e.Graphics;
        var bounds = e.Bounds;
        var background = GetRowBackground(e.Item, e.ItemIndex);
        graphics.FillRectangle(background, bounds);
        graphics.DrawLine(
            RowSeparatorPen,
            bounds.Left,
            bounds.Bottom - 1,
            bounds.Right,
            bounds.Bottom - 1);

        if (row is null || e.ColumnIndex is < 0 or > 5 ||
            UiTheme.IsListViewHeaderFiller(e.Item?.ListView, e.ColumnIndex))
            return;

        var scale = Math.Max(1f, (e.Item?.ListView?.DeviceDpi ?? 96) / 96f);
        var padX = Scale(10, scale);
        var padY = Scale(6, scale);
        var state = graphics.Save();
        graphics.SetClip(bounds);
        try
        {
            var columns = e.Item?.ListView?.Columns.Count ?? 0;
            if (e.ColumnIndex < columns - 1)
            {
                graphics.DrawLine(
                    CellSeparatorPen,
                    bounds.Right - 1,
                    bounds.Top + padY,
                    bounds.Right - 1,
                    bounds.Bottom - padY);
            }

            switch (e.ColumnIndex)
            {
                case 0:
                    PaintRoom(graphics, bounds, row, scale, padX, padY);
                    break;
                case 1:
                    DrawTwoLine(
                        graphics,
                        Inset(bounds, padX, padX),
                        row.MapName,
                        row.ModeLine,
                        UiTheme.BodyFont,
                        UiTheme.TextPrimary,
                        UiTheme.BodyFont,
                        UiTheme.TextSecondary,
                        scale);
                    break;
                case 2:
                    PaintBadges(graphics, bounds, row, scale, padX, padY);
                    break;
                case 3:
                    DrawTwoLine(
                        graphics,
                        Inset(bounds, padX, padX),
                        row.PlayersPrimary,
                        row.PlayersSecondary,
                        UiTheme.SectionFont,
                        UiTheme.TextPrimary,
                        UiTheme.BodyFont,
                        UiTheme.TextMuted,
                        scale);
                    break;
                case 4:
                    DrawSingleLine(
                        graphics,
                        bounds,
                        row.LatencyText,
                        UiTheme.SectionFont,
                        GetMetricColor(row.LatencyTone),
                        padX);
                    break;
                case 5:
                    PaintNat(graphics, bounds, row, scale, padX, padY);
                    break;
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static void PaintRoom(
        Graphics graphics,
        Rectangle bounds,
        ServerRowPresentation row,
        float scale,
        int padX,
        int padY)
    {
        var tileHeight = Math.Min(
            Scale(ThumbnailHeightLogical, scale),
            Math.Max(8, bounds.Height - 2 * padY));
        var tileWidth = Math.Max(2, (int)Math.Round(tileHeight * 16.0 / 9.0));
        var tileX = bounds.Left + padX;
        var tileY = bounds.Top + (bounds.Height - tileHeight) / 2;
        var tile = MapThumbnailCache.GetTile(row.MapPath, tileWidth, tileHeight);
        graphics.DrawImageUnscaled(tile, tileX, tileY);

        var textLeft = tileX + tileWidth + Scale(10, scale);
        var textWidth = bounds.Right - padX - textLeft;
        if (textWidth <= 0)
            return;

        var textBounds = new Rectangle(
            textLeft,
            bounds.Top,
            textWidth,
            bounds.Height);
        DrawTwoLine(
            graphics,
            textBounds,
            row.Title,
            row.Subtitle,
            UiTheme.SectionFont,
            UiTheme.TextPrimary,
            UiTheme.BodyFont,
            UiTheme.TextMuted,
            scale);
    }

    private static void PaintBadges(
        Graphics graphics,
        Rectangle bounds,
        ServerRowPresentation row,
        float scale,
        int padX,
        int padY)
    {
        if (row.Badges.Count == 0)
            return;

        var height = Math.Min(
            Scale(22, scale),
            Math.Max(12, bounds.Height - 2 * padY));
        var top = bounds.Top + (bounds.Height - height) / 2;
        var x = bounds.Left + padX;
        var right = bounds.Right - padX;
        var gap = Scale(6, scale);
        var horizontalPadding = Scale(8, scale);
        var flags = TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding;

        foreach (var badge in row.Badges)
        {
            if (string.IsNullOrEmpty(badge.Text))
                continue;

            var textSize = TextRenderer.MeasureText(
                graphics,
                badge.Text,
                UiTheme.BodyFont,
                new Size(int.MaxValue, int.MaxValue),
                flags);
            var width = textSize.Width + horizontalPadding * 2;
            if (x + width > right)
                break;

            var palette = GetBadgePalette(badge.Tone);
            var chip = new RectangleF(x, top, width, height);
            using var path = HudGeometry.CutCornerPath(
                chip,
                Scale(4, scale),
                topLeft: true,
                topRight: false,
                bottomRight: true,
                bottomLeft: false);
            graphics.FillPath(GetBrush(palette.Background), path);
            graphics.DrawPath(GetPen(palette.Border), path);
            var textBounds = new Rectangle(
                x + horizontalPadding,
                top,
                Math.Max(1, width - horizontalPadding * 2),
                height);
            TextRenderer.DrawText(
                graphics,
                badge.Text,
                UiTheme.BodyFont,
                textBounds,
                palette.Foreground,
                flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            x += width + gap;
        }
    }

    private static void PaintNat(
        Graphics graphics,
        Rectangle bounds,
        ServerRowPresentation row,
        float scale,
        int padX,
        int padY)
    {
        var indicator = GetNatIndicator(row.NatType);
        if (indicator is null)
        {
            DrawSingleLine(
                graphics,
                bounds,
                ServerLatencyPresentation.Missing,
                UiTheme.SectionFont,
                UiTheme.TextMuted,
                padX);
            return;
        }

        var maxHeight = Math.Min(
            Scale(20, scale),
            Math.Max(8, bounds.Height - 2 * padY));
        var barWidth = Math.Max(2, Scale(4, scale));
        var gap = Math.Max(2, Scale(3, scale));
        var x = bounds.Left + padX;
        var bottom = bounds.Top + (bounds.Height + maxHeight) / 2;
        var brush = GetBrush(indicator.Value.Color);
        for (var i = 0; i < indicator.Value.Bars; i++)
        {
            var height = Math.Max(2, (int)Math.Round(maxHeight * (i + 1) / 3.0));
            graphics.FillRectangle(brush, x, bottom - height, barWidth, height);
            x += barWidth + gap;
        }
    }

    private static (int Bars, Color Color)? GetNatIndicator(int? natType)
        => natType switch
        {
            0 or 1 => (3, UiTheme.Success),
            2 => (2, UiTheme.Warning),
            3 => (1, UiTheme.Error),
            _ => null
        };

    private static Color GetMetricColor(ServerBadgeTone tone)
        => tone switch
        {
            ServerBadgeTone.Success => UiTheme.Success,
            ServerBadgeTone.Warning => UiTheme.Warning,
            ServerBadgeTone.Danger => UiTheme.Error,
            ServerBadgeTone.Accent => UiTheme.Accent,
            _ => UiTheme.TextMuted
        };

    private static void DrawSingleLine(
        Graphics graphics,
        Rectangle bounds,
        string text,
        Font font,
        Color color,
        int padX)
    {
        var flags = TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding |
                    TextFormatFlags.Left |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis;
        var rect = Inset(bounds, padX, padX);
        TextRenderer.DrawText(graphics, text, font, rect, color, flags);
    }

    private static void DrawTwoLine(
        Graphics graphics,
        Rectangle textBounds,
        string primary,
        string secondary,
        Font primaryFont,
        Color primaryColor,
        Font secondaryFont,
        Color secondaryColor,
        float scale)
    {
        var hasPrimary = !string.IsNullOrEmpty(primary);
        var hasSecondary = !string.IsNullOrEmpty(secondary);
        if (!hasPrimary && !hasSecondary)
            return;

        var measureFlags = TextFormatFlags.NoPrefix |
                           TextFormatFlags.SingleLine |
                           TextFormatFlags.NoPadding;
        var primaryHeight = hasPrimary
            ? TextRenderer.MeasureText(graphics, "Ag", primaryFont, new Size(1000, 1000), measureFlags).Height
            : 0;
        var secondaryHeight = hasSecondary
            ? TextRenderer.MeasureText(graphics, "Ag", secondaryFont, new Size(1000, 1000), measureFlags).Height
            : 0;
        var gap = hasPrimary && hasSecondary ? Math.Max(1, Scale(1, scale)) : 0;
        var blockHeight = primaryHeight + gap + secondaryHeight;
        var top = textBounds.Top + Math.Max(0, (textBounds.Height - blockHeight) / 2);
        var flags = measureFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        if (hasPrimary)
        {
            var rect = new Rectangle(textBounds.Left, top, textBounds.Width, primaryHeight);
            TextRenderer.DrawText(graphics, primary, primaryFont, rect, primaryColor, flags);
            top += primaryHeight + gap;
        }
        if (hasSecondary)
        {
            var rect = new Rectangle(textBounds.Left, top, textBounds.Width, secondaryHeight);
            TextRenderer.DrawText(graphics, secondary, secondaryFont, rect, secondaryColor, flags);
        }
    }

    private static Rectangle Inset(Rectangle bounds, int left, int right)
        => new(
            bounds.Left + left,
            bounds.Top,
            Math.Max(1, bounds.Width - left - right),
            bounds.Height);

    private static SolidBrush GetRowBackground(ListViewItem? item, int index)
    {
        if (item?.Selected == true)
            return SelectedRowBrush;
        return (index & 1) == 1 ? AlternateRowBrush : RowBrush;
    }

    private static (Color Foreground, Color Border, Color Background) GetBadgePalette(ServerBadgeTone tone)
        => tone switch
        {
            ServerBadgeTone.Success => (
                UiTheme.Success,
                Color.FromArgb(170, UiTheme.Success),
                Color.FromArgb(30, UiTheme.Success)),
            ServerBadgeTone.Warning => (
                UiTheme.Warning,
                Color.FromArgb(170, UiTheme.Warning),
                Color.FromArgb(30, UiTheme.Warning)),
            ServerBadgeTone.Danger => (
                UiTheme.Error,
                Color.FromArgb(180, UiTheme.Error),
                Color.FromArgb(36, UiTheme.Error)),
            ServerBadgeTone.Muted => (
                UiTheme.TextSecondary,
                Color.FromArgb(110, UiTheme.Separator),
                Color.FromArgb(24, UiTheme.TextMuted)),
            _ => (
                UiTheme.Accent,
                UiTheme.AccentBorder,
                Color.FromArgb(30, UiTheme.Accent))
        };

    private static SolidBrush GetBrush(Color color)
    {
        if (!CachedBrushes.TryGetValue(color, out var brush))
        {
            brush = new SolidBrush(color);
            CachedBrushes[color] = brush;
        }
        return brush;
    }

    private static Pen GetPen(Color color)
    {
        if (!CachedPens.TryGetValue(color, out var pen))
        {
            pen = new Pen(color, 1f) { Alignment = PenAlignment.Inset };
            CachedPens[color] = pen;
        }
        return pen;
    }

    private static int Scale(int logicalPixels, float scale)
        => Math.Max(0, (int)Math.Round(logicalPixels * scale));
}
