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

    private sealed class ControlFontState
    {
        internal UiFontKind Role;
        internal bool HasRole;
        internal bool Hooked;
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
    // WinForms rescales a control's Font when a window moves to another DPI
    // monitor. The scaled font is a new, untagged object, so remember the
    // design role per control; a later ApplyToTree can then restore the role
    // from the active pixel set instead of losing the native control's font.
    private static readonly ConditionalWeakTable<Control, ControlFontState> ControlFonts = new();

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
    /// Replaces every design-font instance in the supplied control tree with
    /// the pixel set for the current monitor. After a monitor DPI move the
    /// shell passes only the visible chrome and selected page; hidden pages
    /// call this again just before they are selected.
    /// </summary>
    internal static void ApplyToTree(Control root)
    {
        if (root is null || root.IsDisposed)
            return;

        var active = Active;
        // Suspend every container in the tree, not only the root. Assigning
        // Font raises FontChanged, and unsuspended nested table layouts
        // otherwise run once for every changed control. A DPI move after
        // all feature pages exist could keep the UI thread busy for many
        // seconds. Resume from the leaves so the final layout runs once
        // with all fonts already at the active monitor DPI.
        SuspendLayoutTree(root);
        try
        {
            ApplyToControlRecursive(root, active);
        }
        finally
        {
            ResumeLayoutTree(root);
        }
    }

    private static void SuspendLayoutTree(Control control)
    {
        if (control.IsDisposed || !control.HasChildren)
            return;

        control.SuspendLayout();
        foreach (Control child in control.Controls)
            SuspendLayoutTree(child);
    }

    private static void ResumeLayoutTree(Control control)
    {
        if (control.IsDisposed || !control.HasChildren)
            return;

        foreach (Control child in control.Controls)
            ResumeLayoutTree(child);
        if (!control.IsDisposed)
            control.ResumeLayout(true);
    }

    private static void ApplyToControlRecursive(Control control, UiFontSet active)
    {
        if (control.IsDisposed)
            return;

        if (!ControlFonts.TryGetValue(control, out var state))
        {
            state = new ControlFontState();
            ControlFonts.Add(control, state);
        }

        if (!state.Hooked)
        {
            state.Hooked = true;
            control.FontChanged += OnControlFontChanged;
        }

        UiFontKind? resolved = null;
        if (TryGetExactKind(control.Font, out var exact))
        {
            state.Role = exact;
            state.HasRole = true;
            resolved = exact;
        }
        else if (state.HasRole)
        {
            // WinForms may have rescaled a native child's font during a
            // monitor move; keep the role recorded before that rescale.
            resolved = state.Role;
        }
        else if (TryGuessKind(control.Font, active, out var guessed))
        {
            state.Role = guessed;
            state.HasRole = true;
            resolved = guessed;
        }

        if (resolved is { } kind)
        {
            var target = active[kind];
            if (!ReferenceEquals(control.Font, target))
                control.Font = target;
        }

        foreach (Control child in control.Controls)
            ApplyToControlRecursive(child, active);
    }

    private static void OnControlFontChanged(object? sender, EventArgs e)
    {
        if (sender is not Control control || control.IsDisposed)
            return;

        if (!TryGetExactKind(control.Font, out var kind))
            return;

        if (!ControlFonts.TryGetValue(control, out var state))
        {
            state = new ControlFontState();
            ControlFonts.Add(control, state);
        }

        state.Role = kind;
        state.HasRole = true;
    }

    private static bool TryGetExactKind(Font font, out UiFontKind kind)
    {
        if (Tags.TryGetValue(font, out var tag))
        {
            kind = tag.Kind;
            return true;
        }

        kind = default;
        return false;
    }

    private static bool TryGuessKind(Font font, UiFontSet active, out UiFontKind kind)
    {
        // Fallback for a font instance that was recreated from a design token
        // rather than the cached set. Match the active set so a first-time
        // application can still recover the role.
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
