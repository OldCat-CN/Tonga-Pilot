using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD-styled replacement for the standard Windows message box. Keeps the
/// familiar OK / Yes-No contract so call sites stay simple, while rendering
/// the prompt inside the launcher's dark dialog chrome.
/// </summary>
internal static class UiMessageBox
{
    public static DialogResult Show(
        IWin32Window? owner,
        string text,
        string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None,
        (string Primary, string Alternative)? choices = null)
    {
        var accent = icon switch
        {
            MessageBoxIcon.Error => UiTheme.Error,
            MessageBoxIcon.Warning => UiTheme.Warning,
            MessageBoxIcon.Question => UiTheme.Accent,
            _ => UiTheme.Accent
        };

        const int width = 620;
        const int textWidth = 584;
        var measured = TextRenderer.MeasureText(
            text ?? string.Empty,
            UiFonts.ForDpi(96)[UiFontKind.Body],
            new Size(textWidth, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
        var textHeight = Math.Max(48, measured.Height + 6);
        // Include the HUD header, frame, label margins and full button row.
        var height = Math.Clamp(textHeight + 130, 228, 760);

        using var dialog = new HudDialog(owner, caption, new Size(width, height), accent);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var message = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.BodyFont,
            Margin = new Padding(2, 4, 2, 10),
            UseMnemonic = false
        };
        layout.Controls.Add(message, 0, 0);

        var buttonRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        var primary = new UiButton();
        var secondary = new UiButton();
        var hasSecondary = false;

        switch (buttons)
        {
            case MessageBoxButtons.YesNo:
            case MessageBoxButtons.YesNoCancel:
                primary.Text = Loc.T("是");
                primary.DialogResult = DialogResult.Yes;
                secondary.Text = Loc.T("否");
                secondary.DialogResult = DialogResult.No;
                hasSecondary = true;
                dialog.DefaultCloseResult = DialogResult.No;
                dialog.AcceptButton = primary;
                dialog.CancelButton = secondary;
                break;
            case MessageBoxButtons.OKCancel:
                primary.Text = Loc.T("确定");
                primary.DialogResult = DialogResult.OK;
                secondary.Text = Loc.T("取消");
                secondary.DialogResult = DialogResult.Cancel;
                hasSecondary = true;
                dialog.DefaultCloseResult = DialogResult.Cancel;
                dialog.AcceptButton = primary;
                dialog.CancelButton = secondary;
                break;
            default:
                primary.Text = Loc.T("确定");
                primary.DialogResult = DialogResult.OK;
                dialog.DefaultCloseResult = DialogResult.OK;
                dialog.AcceptButton = primary;
                dialog.CancelButton = primary;
                break;
        }

        if (choices is { } labels)
        {
            // Both actions change files. Closing or pressing Escape must select neither.
            primary.Text = labels.Primary;
            secondary.Text = labels.Alternative;
            dialog.DefaultCloseResult = DialogResult.Cancel;
        }
        UiTheme.StyleStandardButton(primary, primary: true);
        primary.Margin = new Padding(8, 2, 0, 2);
        buttonRow.Controls.Add(primary);

        if (hasSecondary)
        {
            UiTheme.StyleStandardButton(secondary);
            secondary.Margin = new Padding(0, 2, 0, 2);
            buttonRow.Controls.Add(secondary);
        }
        if (choices is not null)
        {
            var cancel = UiFactory.MakeSmallButton(Loc.T("取消"));
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Margin = new Padding(0, 2, 8, 2);
            buttonRow.Controls.Add(cancel);
            dialog.CancelButton = cancel;
        }

        layout.Controls.Add(buttonRow, 0, 1);
        dialog.Content.Controls.Add(layout);
        return dialog.ShowDialog(owner);
    }

    public static DialogResult Show(
        string text,
        string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None)
    {
        return Show(null, text, caption, buttons, icon);
    }
}
