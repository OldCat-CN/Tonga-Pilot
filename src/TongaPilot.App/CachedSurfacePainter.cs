using System;
using System.Collections.Generic;
using System.Drawing;

namespace TongaPilot;

/// <summary>
/// Paints the shared window backdrop and translucent card overlays directly
/// into a control. Transparent WinForms controls normally ask their parent to
/// paint the background; because nearly every HUD container is transparent,
/// that chain used to reach the main window once per visible leaf control.
/// These helpers stop the chain at the nearest cached surface instead.
/// </summary>
internal static class CachedSurfacePainter
{
    internal static Point OffsetInForm(Control control)
    {
        var x = 0;
        var y = 0;
        for (var current = control; current is not null && current is not Form; current = current.Parent)
        {
            x += current.Left;
            y += current.Top;
        }

        return new Point(x, y);
    }

    internal static void PaintBackdrop(Control control, Graphics graphics, Rectangle clipInControl)
    {
        if (clipInControl.Width <= 0 || clipInControl.Height <= 0)
            return;

        var form = control.FindForm();
        if (form is null)
            return;

        LauncherBackdrop.PaintRegion(graphics, form.ClientSize, clipInControl, OffsetInForm(control));
    }

    /// <summary>
    /// Composites the translucent appearance of every ancestor card behind
    /// <paramref name="control"/>. Nested cards (for example the Bot behavior
    /// cards inside the page card) must still show the outer card's tint, but
    /// they must not repeat the outer card's path drawing for every child.
    /// </summary>
    internal static void PaintAncestorCardOverlays(Control control, Graphics graphics, Rectangle clipInControl)
    {
        List<Control>? ancestors = null;
        for (var parent = control.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ICachedCardOverlay)
                (ancestors ??= new List<Control>()).Add(parent);
        }

        if (ancestors is null)
            return;

        var ownOffset = OffsetInForm(control);
        for (var i = ancestors.Count - 1; i >= 0; i--)
        {
            var ancestor = ancestors[i];
            var overlay = ((ICachedCardOverlay)ancestor).GetCardOverlayBitmap();
            if (overlay is null)
                continue;

            var ancestorOffset = OffsetInForm(ancestor);
            var source = new Rectangle(
                clipInControl.X + ownOffset.X - ancestorOffset.X,
                clipInControl.Y + ownOffset.Y - ancestorOffset.Y,
                clipInControl.Width,
                clipInControl.Height);
            var visible = Rectangle.Intersect(
                source, new Rectangle(0, 0, overlay.Width, overlay.Height));
            if (visible.Width <= 0 || visible.Height <= 0)
                continue;

            var destination = new Rectangle(
                clipInControl.X + visible.X - source.X,
                clipInControl.Y + visible.Y - source.Y,
                visible.Width,
                visible.Height);
            graphics.DrawImage(overlay, destination, visible, GraphicsUnit.Pixel);
        }
    }
}

/// <summary>
/// Implemented by controls that expose a cached, transparent overlay bitmap in
/// their own client coordinates.
/// </summary>
internal interface ICachedCardOverlay
{
    Bitmap? GetCardOverlayBitmap();
}
