using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Shared, page-neutral control factories. Keeping these here lets pages be
/// extracted without retaining private helper methods on MainForm.
/// </summary>
internal static class UiFactory
{
    /// <summary>
    /// WinForms selects the whole edit text when an editable ComboBox using
    /// SuggestAppend/Append receives focus. Keep the autocomplete behavior,
    /// but move the caret to the end instead of leaving the text selected.
    /// The reset has to run after the focus message, hence BeginInvoke.
    /// </summary>
    public static void PreventAutoSelectAll(ComboBox combo)
    {
        if (combo is null)
            throw new ArgumentNullException(nameof(combo));

        combo.HandleCreated += (_, _) => DeferClearSelection(combo);
        combo.Enter += (_, _) => DeferClearSelection(combo);
        combo.Leave += (_, _) => DeferClearSelection(combo);
        combo.DropDownClosed += (_, _) => DeferClearSelection(combo);
        combo.SelectionChangeCommitted += (_, _) => DeferClearSelection(combo);
        combo.SelectedIndexChanged += (_, _) => DeferClearSelection(combo);
        combo.TextChanged += (_, _) => DeferClearSelection(combo);
    }

    /// <summary>
    /// Clears a whole-text selection without changing the caret position for
    /// callers that select a value programmatically while the dropdown is not
    /// focused.
    /// </summary>
    public static void ClearComboBoxSelection(ComboBox combo)
    {
        if (combo is null || combo.IsDisposed)
            return;

        if (combo is HudComboBox hudCombo)
            hudCombo.ClearEditSelection();

        if (combo.SelectionLength > 0 &&
            combo.SelectionLength == combo.Text.Length)
        {
            combo.SelectionStart = combo.Text.Length;
            combo.SelectionLength = 0;
        }
    }

    public static void DeferClearSelection(ComboBox combo)
    {
        if (combo.IsDisposed || !combo.IsHandleCreated)
            return;

        try
        {
            combo.BeginInvoke((Action)(() => ClearComboBoxSelection(combo)));
        }
        catch (InvalidOperationException)
        {
        }
    }

    public static Button MakeActionButton(string text)
    {
        var button = new UiButton { Text = text };
        UiTheme.StyleStandardButton(button, primary: true);
        return button;
    }

    public static Button MakeSmallButton(string text)
    {
        var button = new UiButton { Text = text };
        UiTheme.StyleStandardButton(button);
        return button;
    }

    public static UiNumericUpDown MakeNumeric(decimal minimum, decimal maximum)
    {
        return new UiNumericUpDown
        {
            Minimum = minimum,
            Maximum = maximum,
            Size = new Size(120, UiTheme.InputHeight),
            MinimumSize = new Size(120, UiTheme.InputHeight),
            Value = minimum,
            Anchor = AnchorStyles.Left,
            ThousandsSeparator = false
        };
    }

    public static void AddHostRow(TableLayoutPanel layout, int row, string labelText, Control control)
    {
        layout.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 10, 0)
        }, 0, row);
        if (control is TextBoxBase or ComboBox or UiTextBox)
            UiTheme.CenterRowControl(control, stretchWidth: true);
        layout.Controls.Add(control, 1, row);
    }
}
