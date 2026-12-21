using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Applies the active language to controls built from Simplified Chinese source
/// text. The source text is kept in Control.Tag so the whole tree can be
/// switched again without rebuilding the window or losing live state.
/// </summary>
internal static class UiLocalization
{
    private sealed class HintSource
    {
        public HintSource(string source) => Source = source;

        public string Source { get; }
    }

    private static readonly ConditionalWeakTable<UiTextBox, HintSource> HintSources = new();

    public static void Apply(Control root)
    {
        if (root is null)
            return;

        ApplyControl(root);
        foreach (Control child in root.Controls)
            Apply(child);
    }

    // Language switching suspends the control trees and resumes them itself:
    // hidden pages are intentionally left dirty and lay out only on display.

    internal static void SuspendLayoutTree(Control control)
    {
        // Suspend containers only. Leaf controls (labels, buttons, combo
        // boxes) must keep recalculating AutoSize from their new text while
        // the surrounding container layout is frozen.
        if (!control.HasChildren)
            return;
        control.SuspendLayout();
        foreach (Control child in control.Controls)
            SuspendLayoutTree(child);
    }

    internal static void ResumeLayoutTree(Control control, bool performLayout)
    {
        if (!control.HasChildren)
            return;
        foreach (Control child in control.Controls)
            ResumeLayoutTree(child, performLayout);
        control.ResumeLayout(performLayout);
    }

    /// <summary>
    /// Finishes a page layout that was deliberately deferred while its text
    /// changed. Called once, when a page becomes visible again.
    /// </summary>
    internal static void PerformLayoutTree(Control control)
    {
        foreach (Control child in control.Controls)
            PerformLayoutTree(child);
        control.PerformLayout();
    }

    private static void ApplyControl(Control control)
    {
        if (control is UiTextBox hintBox)
        {
            if (!HintSources.TryGetValue(hintBox, out var hint))
            {
                if (LauncherLocalization.HasSource(hintBox.HintText))
                {
                    hint = new HintSource(hintBox.HintText);
                    HintSources.Add(hintBox, hint);
                }
            }

            if (hint is not null)
            {
                var translatedHint = Loc.T(hint.Source);
                if (!string.Equals(hintBox.HintText, translatedHint, StringComparison.Ordinal))
                    hintBox.HintText = translatedHint;
            }
        }

        // Never translate user-entered text or ComboBox data; only the
        // UiTextBox hint text is localized above.
        if (control is UiTextBox or UiNumericUpDown or TextBoxBase or ComboBox or ListControl)
            return;

        if (control.Tag is string source)
        {
            if (LauncherLocalization.HasSource(source))
            {
                var translated = Loc.T(source);
                if (!string.Equals(control.Text, translated, StringComparison.Ordinal))
                    control.Text = translated;
            }
            return;
        }

        if (!LauncherLocalization.HasSource(control.Text))
            return;

        source = control.Text;
        control.Tag = source;
        var localized = Loc.T(source);
        if (!string.Equals(control.Text, localized, StringComparison.Ordinal))
            control.Text = localized;
    }
}
