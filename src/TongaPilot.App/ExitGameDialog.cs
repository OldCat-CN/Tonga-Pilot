using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

internal static class ExitGameDialog
{
    public static bool Confirm(IWin32Window owner)
    {
        var title = Loc.T("关闭游戏并退出？");
        var body = Loc.T(
            "关闭启动器将同时关闭正在运行的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
            "如果游戏没有及时响应关闭，将被强制结束。不会结束 Steam 或 EAAC 服务。\n\n" +
            "是否关闭游戏并退出启动器？");
        const int width = 620;
        const int textWidth = 568;
        const TextFormatFlags flags = TextFormatFlags.WordBreak |
                                      TextFormatFlags.NoPrefix |
                                      TextFormatFlags.TextBoxControl;
        var bodyHeight = TextRenderer.MeasureText(
            body, UiFonts.ForDpi(96)[UiFontKind.Body], new Size(textWidth, 0), flags).Height;
        var height = Math.Clamp(bodyHeight + 132, 252, 620);

        using var dialog = new HudDialog(owner, title, new Size(width, height), UiTheme.Warning);
        dialog.DefaultCloseResult = DialogResult.Cancel;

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
            Text = body,
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.BodyFont,
            Margin = new Padding(2, 4, 2, 10),
            UseMnemonic = false
        };

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        var confirm = new UiButton { Text = Loc.T("确认关闭") };
        UiTheme.StyleStandardButton(confirm, danger: true);
        confirm.DialogResult = DialogResult.OK;
        confirm.Margin = new Padding(8, 2, 0, 2);
        var cancel = new UiButton { Text = Loc.T("取消") };
        UiTheme.StyleStandardButton(cancel);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Margin = new Padding(0, 2, 0, 2);
        footer.Controls.Add(confirm);
        footer.Controls.Add(cancel);

        layout.Controls.Add(message, 0, 0);
        layout.Controls.Add(footer, 0, 1);
        dialog.Content.Controls.Add(layout);
        // Closing the launcher also ends BFV, so Enter/Esc and the title-bar
        // close button must land on the safe action unless the user explicitly
        // focuses and activates the destructive button.
        dialog.AcceptButton = cancel;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => cancel.Focus();

        return dialog.ShowDialog(owner) == DialogResult.OK;
    }
}
