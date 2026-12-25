using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Drawing primitives shared by the single-canvas start page and its card
/// renderers. They mirror the existing HUD controls so the canvas keeps the
/// same visual language without creating one child window per element.
/// </summary>
internal static class StartPagePainting
{
    internal const TextFormatFlags WrapFlags =
        TextFormatFlags.WordBreak |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.TextBoxControl;

    internal static Size MeasureWrapped(string? text, Font font, int maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
            return new Size(0, 0);

        return TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(1, maxWidth), 0),
            WrapFlags);
    }

    internal static void DrawWrapped(
        Graphics graphics,
        string? text,
        Font font,
        Rectangle bounds,
        Color color,
        TextFormatFlags flags = WrapFlags)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        TextRenderer.DrawText(graphics, text, font, bounds, color, flags);
    }

    internal static void DrawSingleLine(
        Graphics graphics,
        string? text,
        Font font,
        Rectangle bounds,
        Color color,
        TextFormatFlags extra = 0)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        TextRenderer.DrawText(
            graphics,
            text,
            font,
            bounds,
            color,
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis |
            extra);
    }

    internal static Size MeasureStandardButton(string? text, float scale)
    {
        var textSize = TextRenderer.MeasureText(text ?? string.Empty, UiTheme.BodyFont);
        var width = Math.Max(
            (int)Math.Round(UiTheme.StandardButtonMinWidth * scale),
            textSize.Width + (int)Math.Round(32f * scale));
        var height = Math.Max(
            (int)Math.Round(UiTheme.StandardButtonMinHeight * scale),
            textSize.Height + (int)Math.Round(10f * scale));
        return new Size(width, height);
    }

    internal static RectangleF DrawCardBackground(
        Graphics graphics,
        RectangleF bounds,
        int dpi,
        Color cardColor,
        Color borderColor,
        bool showDecorations = true)
    {
        if (bounds.Width <= 2f || bounds.Height <= 2f)
            return bounds;

        var width = Math.Max(3, (int)Math.Round(bounds.Width));
        var height = Math.Max(3, (int)Math.Round(bounds.Height));
        var key = new CardOverlayKey(width, height, dpi, cardColor, borderColor, showDecorations);
        var overlay = CardOverlayCache.Get(key, UiInteractiveResize.IsActive);
        if (overlay is not null)
        {
            var state = graphics.Save();
            try
            {
                graphics.CompositingMode = CompositingMode.SourceOver;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.None;
                graphics.DrawImage(
                    overlay,
                    bounds,
                    new Rectangle(0, 0, overlay.Width, overlay.Height),
                    GraphicsUnit.Pixel);
            }
            finally
            {
                graphics.Restore(state);
            }
            return bounds;
        }

        var translate = graphics.Save();
        try
        {
            graphics.TranslateTransform(bounds.Left, bounds.Top);
            LauncherCardPanel.DrawOverlay(
                graphics,
                new Size(width, height),
                dpi / 96f,
                cardColor,
                borderColor,
                showDecorations);
        }
        finally
        {
            graphics.Restore(translate);
        }
        return bounds;
    }

    internal static void DrawStandardButton(
        Graphics graphics,
        RectangleF bounds,
        string? text,
        UiButtonVariant variant,
        bool enabled,
        bool hovered,
        bool pressed,
        bool focused,
        float scale)
    {
        var rect = new RectangleF(
            bounds.X + 0.5f,
            bounds.Y + 0.5f,
            Math.Max(0f, bounds.Width - 1f),
            Math.Max(0f, bounds.Height - 1f));
        if (rect.Width <= 1f || rect.Height <= 1f)
            return;

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var cut = Math.Max(7f, 9f * scale);
            using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
            var (fill, border, textColor, glow) = ResolveButtonColors(variant, enabled, hovered, pressed);
            if (glow.A > 0)
            {
                using var glowPen = new Pen(glow, Math.Max(4f, 5f * scale));
                graphics.DrawPath(glowPen, path);
            }

            using (var brush = new SolidBrush(fill))
                graphics.FillPath(brush, path);
            using (var pen = new Pen(border, 1f))
                graphics.DrawPath(pen, path);

            if (enabled)
            {
                using var accent = new Pen(
                    variant == UiButtonVariant.Danger ? UiTheme.DangerBorder : UiTheme.Accent,
                    1f);
                var accentTop = rect.Top + cut + 4f;
                var accentBottom = rect.Bottom - 4f;
                if (accentBottom > accentTop)
                {
                    graphics.DrawLine(
                        accent,
                        rect.Left + 2f,
                        accentTop,
                        rect.Left + 2f,
                        Math.Min(accentBottom, accentTop + 22f * scale));
                }
            }

            var paddingX = (int)Math.Round(16f * scale);
            var paddingY = (int)Math.Round(5f * scale);
            var textRect = new Rectangle(
                (int)Math.Round(bounds.X) + paddingX,
                (int)Math.Round(bounds.Y) + paddingY,
                Math.Max(0, (int)Math.Round(bounds.Width) - paddingX * 2),
                Math.Max(0, (int)Math.Round(bounds.Height) - paddingY * 2));
            TextRenderer.DrawText(
                graphics,
                text ?? string.Empty,
                UiTheme.BodyFont,
                textRect,
                textColor,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);

            if (focused)
            {
                var focusBounds = RectangleF.Inflate(rect, -3f, -3f);
                if (focusBounds.Width > 0f && focusBounds.Height > 0f)
                {
                    using var focusPen = new Pen(UiTheme.FocusRing, 1f) { DashStyle = DashStyle.Dot };
                    using var focusPath = HudGeometry.CutCornerPath(
                        focusBounds,
                        Math.Max(5f, 7f * scale),
                        topLeft: true,
                        bottomRight: true);
                    graphics.DrawPath(focusPen, focusPath);
                }
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static void DrawSplitButton(
        Graphics graphics,
        RectangleF bounds,
        string? text,
        bool enabled,
        bool hoverPrimary,
        bool hoverArrow,
        bool pressedPrimary,
        bool pressedArrow,
        bool focused,
        float scale)
    {
        var rect = new RectangleF(
            bounds.X + 0.5f,
            bounds.Y + 0.5f,
            Math.Max(0f, bounds.Width - 1f),
            Math.Max(0f, bounds.Height - 1f));
        if (rect.Width <= 1f || rect.Height <= 1f)
            return;

        var arrowWidth = Math.Max(28f, (float)Math.Round(UiTheme.SplitArrowWidth * scale));
        var dividerX = rect.Right - arrowWidth;
        if (dividerX <= rect.Left + 1f)
            return;

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var cut = Math.Max(7f, 9f * scale);
            using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
            var (leftFill, rightFill, border, textColor, glow) = ResolveSplitColors(
                enabled,
                hoverPrimary,
                hoverArrow,
                pressedPrimary,
                pressedArrow);
            if (glow.A > 0)
            {
                using var glowPen = new Pen(glow, Math.Max(4f, 5f * scale));
                graphics.DrawPath(glowPen, path);
            }

            using (var brush = new SolidBrush(leftFill))
                graphics.FillPath(brush, path);

            var arrowBounds = new RectangleF(dividerX, rect.Top, rect.Right - dividerX, rect.Height);
            using (var arrowPath = HudGeometry.CutCornerPath(
                       arrowBounds,
                       cut,
                       topLeft: false,
                       bottomRight: true))
            using (var arrowBrush = new SolidBrush(rightFill))
            {
                graphics.FillPath(arrowBrush, arrowPath);
            }

            using (var dividerPen = new Pen(
                       enabled ? Color.FromArgb(92, UiTheme.AccentBorder) : Color.FromArgb(80, UiTheme.DisabledText),
                       1f))
            {
                graphics.DrawLine(dividerPen, dividerX, rect.Top, dividerX, rect.Bottom);
            }

            using (var borderPen = new Pen(border, 1f))
                graphics.DrawPath(borderPen, path);

            if (enabled)
            {
                using var accent = new Pen(UiTheme.Accent, 1f);
                var accentTop = rect.Top + cut + 4f;
                var accentBottom = rect.Bottom - 4f;
                if (accentBottom > accentTop)
                {
                    graphics.DrawLine(
                        accent,
                        rect.Left + 2f,
                        accentTop,
                        rect.Left + 2f,
                        Math.Min(accentBottom, accentTop + 22f * scale));
                }
            }

            var textRect = Rectangle.Round(new RectangleF(
                rect.Left,
                rect.Top,
                Math.Max(0f, dividerX - rect.Left),
                rect.Height));
            TextRenderer.DrawText(
                graphics,
                text ?? string.Empty,
                UiTheme.LargeButtonFont,
                textRect,
                textColor,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);

            var arrowCenterX = dividerX + (rect.Right - dividerX) / 2f;
            var arrowCenterY = rect.Top + rect.Height / 2f;
            var halfWidth = Math.Max(4f, 7f * scale);
            var halfHeight = Math.Max(2.5f, 4f * scale);
            using (var chevron = new Pen(textColor, Math.Max(1.6f, 2f * scale))
                   {
                       LineJoin = LineJoin.Miter
                   })
            {
                graphics.DrawLines(
                    chevron,
                    new[]
                    {
                        new PointF(arrowCenterX - halfWidth, arrowCenterY - halfHeight),
                        new PointF(arrowCenterX, arrowCenterY + halfHeight),
                        new PointF(arrowCenterX + halfWidth, arrowCenterY - halfHeight)
                    });
            }

            if (focused)
            {
                var focusBounds = RectangleF.Inflate(rect, -3f, -3f);
                if (focusBounds.Width > 0f && focusBounds.Height > 0f)
                {
                    using var focusPen = new Pen(UiTheme.FocusRing, 1f) { DashStyle = DashStyle.Dot };
                    using var focusPath = HudGeometry.CutCornerPath(
                        focusBounds,
                        Math.Max(5f, 7f * scale),
                        topLeft: true,
                        bottomRight: true);
                    graphics.DrawPath(focusPen, focusPath);
                }
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static void DrawDivider(Graphics graphics, RectangleF bounds, float scale)
    {
        if (bounds.Width <= 1f)
            return;

        var y = bounds.Top + Math.Max(1f, bounds.Height / 2f);
        var accentLength = Math.Min(bounds.Width, 88f * scale);
        using var dim = new Pen(Color.FromArgb(90, UiTheme.CardBorder), 1f);
        using var bright = new Pen(UiTheme.Accent, 1f);
        graphics.DrawLine(dim, bounds.Left, y, bounds.Right, y);
        graphics.DrawLine(bright, bounds.Left, y, bounds.Left + accentLength, y);

        var notch = 6f * scale;
        if (bounds.Width > accentLength + notch * 2f)
        {
            var x = bounds.Left + accentLength + notch;
            graphics.DrawLine(bright, x, y - notch / 2f, x + notch / 2f, y);
            graphics.DrawLine(bright, x + notch / 2f, y, x, y + notch / 2f);
        }

        using var tail = new Pen(Color.FromArgb(120, UiTheme.HoloBlue), 1f);
        var tailStart = Math.Max(bounds.Left + accentLength + notch * 3f, bounds.Right - 48f * scale);
        if (tailStart < bounds.Right)
            graphics.DrawLine(tail, tailStart, y, bounds.Right, y);
    }

    internal static void DrawProgress(Graphics graphics, RectangleF bounds, int? percent, bool active, float scale)
    {
        if (!active || bounds.Width <= 2f || bounds.Height <= 2f)
            return;

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(
                bounds.X + 0.5f,
                bounds.Y + 0.5f,
                bounds.Width - 1f,
                bounds.Height - 1f);
            using var track = HudGeometry.CutCornerPath(
                rect,
                2f * scale,
                topLeft: true,
                bottomRight: true,
                topRight: true,
                bottomLeft: true);
            using (var brush = new SolidBrush(UiTheme.InputSurface))
                graphics.FillPath(brush, track);
            using (var pen = new Pen(UiTheme.Separator, 1f))
                graphics.DrawPath(pen, track);

            using var clip = new Region(track);
            graphics.SetClip(clip, CombineMode.Intersect);
            var fill = percent is { } value
                ? new RectangleF(
                    bounds.Left,
                    bounds.Top,
                    Math.Max(2f, bounds.Width * Math.Clamp(value, 0, 100) / 100f),
                    bounds.Height)
                : MarqueeSegment(bounds, scale);
            using (var brush = new SolidBrush(UiTheme.Accent))
                graphics.FillRectangle(brush, fill);

            using var tick = new Pen(Color.FromArgb(95, UiTheme.WindowFallback), 1f);
            for (var i = 1; i < 4; i++)
            {
                var x = bounds.Left + bounds.Width * i / 4f;
                graphics.DrawLine(tick, x, bounds.Top + 1f, x, bounds.Bottom - 1f);
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static void DrawUpwardArrow(Graphics graphics, RectangleF bounds, Color color, float scale)
    {
        if (bounds.Width <= 2f || bounds.Height <= 2f)
            return;

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var pen = new Pen(color, Math.Max(1.6f, 2f * scale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            var centerX = bounds.Left + bounds.Width / 2f;
            var top = bounds.Top + bounds.Height * 0.12f;
            var bottom = bounds.Top + bounds.Height * 0.88f;
            var wing = bounds.Width * 0.34f;
            var wingY = bounds.Top + bounds.Height * 0.42f;
            graphics.DrawLine(pen, centerX, bottom, centerX, top);
            graphics.DrawLine(pen, centerX, top, centerX - wing, wingY);
            graphics.DrawLine(pen, centerX, top, centerX + wing, wingY);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static RectangleF MarqueeSegment(RectangleF bounds, float scale)
    {
        var width = Math.Max(24f * scale, bounds.Width * 0.28f);
        var span = bounds.Width + width + 16f * scale;
        var phase = (Environment.TickCount64 % 1000) / 1000f;
        return new RectangleF(bounds.Left + phase * span - width, bounds.Top, width, bounds.Height);
    }

    private static (Color Fill, Color Border, Color Text, Color Glow) ResolveButtonColors(
        UiButtonVariant variant,
        bool enabled,
        bool hovered,
        bool pressed)
    {
        if (!enabled)
            return (UiTheme.DisabledSurface, Color.FromArgb(80, UiTheme.DisabledText), UiTheme.DisabledText, Color.Transparent);

        if (pressed)
        {
            return variant switch
            {
                UiButtonVariant.Primary =>
                    (UiTheme.PrimaryPressed, UiTheme.Accent, UiTheme.TextPrimary, Color.FromArgb(42, UiTheme.Accent)),
                UiButtonVariant.Danger =>
                    (UiTheme.DangerPressed, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.FromArgb(40, UiTheme.Error)),
                _ => (UiTheme.SecondaryPressed, UiTheme.SecondaryBorder, UiTheme.TextPrimary, Color.Transparent)
            };
        }

        if (hovered)
        {
            return variant switch
            {
                UiButtonVariant.Primary =>
                    (UiTheme.PrimaryHover, UiTheme.AccentHover, UiTheme.TextPrimary, Color.FromArgb(78, UiTheme.Accent)),
                UiButtonVariant.Danger =>
                    (UiTheme.DangerHover, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.FromArgb(55, UiTheme.Error)),
                _ => (UiTheme.SecondaryHover, UiTheme.AccentBorder, UiTheme.TextPrimary, Color.FromArgb(32, UiTheme.Accent))
            };
        }

        return variant switch
        {
            UiButtonVariant.Primary =>
                (UiTheme.PrimarySurface, UiTheme.AccentBorder, UiTheme.TextPrimary, Color.FromArgb(30, UiTheme.Accent)),
            UiButtonVariant.Danger =>
                (UiTheme.DangerSurface, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.Transparent),
            _ => (UiTheme.SecondarySurface, UiTheme.SecondaryBorder, UiTheme.TextPrimary, Color.Transparent)
        };
    }

    private static (Color LeftFill, Color RightFill, Color Border, Color Text, Color Glow) ResolveSplitColors(
        bool enabled,
        bool hoverPrimary,
        bool hoverArrow,
        bool pressedPrimary,
        bool pressedArrow)
    {
        if (!enabled)
        {
            return (
                UiTheme.DisabledSurface,
                UiTheme.DisabledSurface,
                Color.FromArgb(80, UiTheme.DisabledText),
                UiTheme.DisabledText,
                Color.Transparent);
        }

        var leftFill = pressedPrimary
            ? UiTheme.PrimaryPressed
            : hoverPrimary ? UiTheme.PrimaryHover : UiTheme.PrimarySurface;
        var rightFill = pressedArrow
            ? UiTheme.PrimaryPressed
            : hoverArrow ? UiTheme.PrimaryHover : UiTheme.PrimarySurface;
        var hot = pressedPrimary || hoverPrimary || pressedArrow || hoverArrow;
        var border = hot ? UiTheme.AccentHover : UiTheme.AccentBorder;
        var glow = hot
            ? Color.FromArgb(pressedPrimary || pressedArrow ? 38 : 64, UiTheme.Accent)
            : Color.FromArgb(30, UiTheme.Accent);
        return (leftFill, rightFill, border, UiTheme.TextPrimary, glow);
    }
}
