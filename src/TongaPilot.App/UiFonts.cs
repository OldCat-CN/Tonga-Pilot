using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Design-time font roles. The point-unit fonts below are templates only; UI
/// controls receive the per-monitor pixel-unit set from <see cref="UiFonts"/>.
/// </summary>
internal enum UiFontKind
{
    Body,
    Subtitle,
    Section,
    PageTitle,
    Hero,
    LargeButton,
    Mono,
    Tech,
    TechBold,
    DisplaySmall,
    LoadingTitle,
    MonoValue,
}

/// <summary>
/// Pixel-unit fonts for one UI scale. Geometry in custom-drawn controls is
/// computed from DeviceDpi, so text must use the same effective scale.
/// </summary>
internal sealed class UiFontSet
{
    private readonly Font[] _fonts;

    internal UiFontSet(Font[] fonts)
    {
        _fonts = fonts;
    }

    internal Font this[UiFontKind kind] => _fonts[(int)kind];
}

/// <summary>
/// Creates and caches the UI's per-monitor pixel fonts. Point-unit fonts are
/// resolved against the system/primary display DPI by GDI/GDI+, so they make
/// text ~1.5x too large on a 100% monitor beside a 150% primary even though
/// the window geometry uses the current monitor's DeviceDpi. Pixel fonts are
/// built from the 96-DPI design tokens and scaled explicitly by the active
/// DeviceDpi, keeping text and geometry on the same scale.
/// </summary>
internal static class UiFonts
{
    private const float DesignDpi = 96f;
    private const int MinimumDpi = 48;
    private const int MaximumDpi = 768;

    private sealed class FontTag
    {
        internal FontTag(UiFontKind kind)
        {
            Kind = kind;
        }

        internal UiFontKind Kind { get; }
    }

    private static readonly Font[] DesignFonts =
    {
        new(UiTheme.FontFamilyName, 9.5F, FontStyle.Regular, GraphicsUnit.Point),
        new(UiTheme.FontFamilyName, 11F, FontStyle.Regular, GraphicsUnit.Point),
        new(UiTheme.FontFamilyName, 11F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.DisplayFontFamilyName, 16.5F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.DisplayFontFamilyName, 28F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.DisplayFontFamilyName, 12.5F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.MonoFontFamilyName, 9.5F, FontStyle.Regular, GraphicsUnit.Point),
        new(UiTheme.MonoFontFamilyName, 8.25F, FontStyle.Regular, GraphicsUnit.Point),
        new(UiTheme.MonoFontFamilyName, 9.25F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.DisplayFontFamilyName, 11F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.DisplayFontFamilyName, 24F, FontStyle.Bold, GraphicsUnit.Point),
        new(UiTheme.MonoFontFamilyName, 14F, FontStyle.Bold, GraphicsUnit.Point)
    };

    private static readonly Dictionary<int, UiFontSet> Cache = new();
    private static readonly ConditionalWeakTable<Font, FontTag> Tags = new();

    [ThreadStatic]
    private static int _activeDpi;

    static UiFonts()
    {
        for (var i = 0; i < DesignFonts.Length; i++)
            Tags.Add(DesignFonts[i], new FontTag((UiFontKind)i));
    }

    internal static int ActiveDpi
    {
        get
        {
            var dpi = _activeDpi;
            return dpi >= MinimumDpi && dpi <= MaximumDpi ? dpi : (int)DesignDpi;
        }
    }

    internal static UiFontSet Active => ForDpi(ActiveDpi);

    internal static void SetActiveDpi(int dpi)
    {
        if (dpi >= MinimumDpi && dpi <= MaximumDpi)
            _activeDpi = dpi;
    }

    internal static UiFontSet ForDpi(int dpi)
    {
        dpi = Math.Clamp(dpi, MinimumDpi, MaximumDpi);
        lock (Cache)
        {
            if (Cache.TryGetValue(dpi, out var fonts))
                return fonts;

            var scale = dpi / DesignDpi;
            var scaled = new Font[DesignFonts.Length];
            for (var i = 0; i < DesignFonts.Length; i++)
            {
                scaled[i] = CreatePixelFontCore(DesignFonts[i], scale);
                Tags.Add(scaled[i], new FontTag((UiFontKind)i));
            }

            fonts = new UiFontSet(scaled);
            Cache.Add(dpi, fonts);
            return fonts;
        }
    }

    /// <summary>
    /// Creates a disposable pixel font for a dedicated renderer (for example
    /// the independent loading thread), using the same design tokens.
    /// </summary>
    internal static Font CreatePixelFont(UiFontKind kind, float uiScale)
    {
        var scale = Math.Max(0.1f, uiScale);
        return CreatePixelFontCore(DesignFonts[(int)kind], scale);
    }

    private static Font CreatePixelFontCore(Font designFont, float scale) =>
        new(
            designFont.FontFamily,
            designFont.SizeInPoints * (DesignDpi / 72f) * scale,
            designFont.Style,
            GraphicsUnit.Pixel);

    /// <summary>
    /// Replaces every design-font instance in the control tree with the pixel
    /// set for the current monitor. Inactive pages and dialogs are included so
    /// that switching pages after a monitor move cannot leave point fonts
    /// behind.
    /// </summary>
    internal static void ApplyToTree(Control root)
    {
        if (root is null || root.IsDisposed)
            return;

        try
        {
            var active = Active;
            root.SuspendLayout();
            ApplyToControlRecursive(root, active);
        }
        finally
        {
            if (!root.IsDisposed)
                root.ResumeLayout(true);
        }
    }

    private static void ApplyToControlRecursive(Control control, UiFontSet active)
    {
        if (control.IsDisposed)
            return;

        if (TryGetKind(control.Font, active, out var kind))
        {
            var target = active[kind];
            if (!ReferenceEquals(control.Font, target))
                control.Font = target;
        }

        foreach (Control child in control.Controls)
            ApplyToControlRecursive(child, active);
    }

    private static bool TryGetKind(Font font, UiFontSet active, out UiFontKind kind)
    {
        if (Tags.TryGetValue(font, out var tag))
        {
            kind = tag.Kind;
            return true;
        }

        // Fallback for a font instance that was recreated by WinForms or from
        // a design token rather than the cached set. Match the active set so a
        // DPI change can still recover the role after a layout rescale.
        for (var i = 0; i < DesignFonts.Length; i++)
        {
            var candidate = active[(UiFontKind)i];
            if (!string.Equals(font.FontFamily.Name, candidate.FontFamily.Name, StringComparison.Ordinal) ||
                font.Style != candidate.Style)
            {
                continue;
            }

            if (font.Unit == GraphicsUnit.Pixel &&
                Math.Abs(font.Size - candidate.Size) < 0.1f)
            {
                kind = (UiFontKind)i;
                return true;
            }

            if (font.Unit == GraphicsUnit.Point &&
                Math.Abs(font.SizeInPoints - DesignFonts[i].SizeInPoints) < 0.05f)
            {
                kind = (UiFontKind)i;
                return true;
            }
        }

        kind = default;
        return false;
    }
}
