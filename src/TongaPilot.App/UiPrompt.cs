using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

internal static class UiPrompt
{
    public static string? Text(IWin32Window owner, string title, string label, string initial = "", bool password = false)
    {
        using var dialog = new HudDialog(owner, title, new Size(480, 190));
        dialog.DefaultCloseResult = DialogResult.Cancel;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var labelControl = new Label
        {
            Text = label,
            AutoSize = true,
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 8)
        };
        var input = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Text = initial,
            UseSystemPasswordChar = password,
            Margin = new Padding(0, 0, 0, 8)
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        var ok = new UiButton
        {
            Text = Loc.T("确定"),
            DialogResult = DialogResult.OK
        };
        UiTheme.StyleStandardButton(ok, primary: true);
        ok.Margin = new Padding(8, 2, 0, 2);
        var cancel = new UiButton
        {
            Text = Loc.T("取消"),
            DialogResult = DialogResult.Cancel
        };
        UiTheme.StyleStandardButton(cancel);
        cancel.Margin = new Padding(0, 2, 0, 2);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        layout.Controls.Add(labelControl, 0, 0);
        layout.Controls.Add(input, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        dialog.Content.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        UiTheme.ApplyToPage(dialog);

        dialog.Shown += (_, _) =>
        {
            input.SelectAll();
            input.Focus();
        };

        return dialog.ShowDialog(owner) == DialogResult.OK ? input.Text : null;
    }

    public static void Info(IWin32Window owner, string title, string text)
    {
        using var dialog = new HudDialog(owner, title, new Size(780, 540));
        dialog.DefaultCloseResult = DialogResult.OK;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var content = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Text = text,
            Margin = new Padding(0, 0, 0, 10)
        };
        var close = new UiButton
        {
            Text = Loc.T("关闭"),
            Dock = DockStyle.Right
        };
        UiTheme.StyleStandardButton(close, primary: true);
        close.Margin = new Padding(0);
        close.Click += (_, _) => dialog.Close();

        layout.Controls.Add(content, 0, 0);
        layout.Controls.Add(close, 0, 1);
        dialog.Content.Controls.Add(layout);
        dialog.AcceptButton = close;
        dialog.CancelButton = close;
        UiTheme.ApplyToPage(dialog);
        dialog.ShowDialog(owner);
    }
}
