using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

internal static class StartupCleanupDialog
{
    public static bool Confirm(IWin32Window owner, bool waiting)
    {
        var title = Loc.T("清理后台进程？");
        var body = BuildBody(waiting);
        var warning = Loc.T("不会结束 Steam，也不会结束 EAAC 服务。");
        const int width = 640;
        const int textWidth = 584;
        const TextFormatFlags flags = TextFormatFlags.WordBreak |
                                      TextFormatFlags.NoPrefix |
                                      TextFormatFlags.TextBoxControl;
        var bodyHeight = TextRenderer.MeasureText(
            body, UiFonts.ForDpi(96)[UiFontKind.Body], new Size(textWidth, 0), flags).Height;
        var warningHeight = TextRenderer.MeasureText(
            warning, UiFonts.ForDpi(96)[UiFontKind.Body], new Size(textWidth, 0), flags).Height;
        var height = Math.Clamp(bodyHeight + warningHeight + 150, 260, 760);

        using var dialog = new HudDialog(owner, title, new Size(width, height), UiTheme.Warning);
        dialog.DefaultCloseResult = DialogResult.Cancel;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
        var warningLabel = new Label
        {
            Text = warning,
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = warningHeight + 4,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Warning,
            Font = UiTheme.BodyFont,
            Margin = new Padding(2, 0, 2, 10),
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
        var confirm = new UiButton { Text = Loc.T("清理后台进程") };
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
        layout.Controls.Add(warningLabel, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        dialog.Content.Controls.Add(layout);
        // Destructive confirmation intentionally starts on Cancel; Enter must
        // not accidentally terminate BFV/EA processes.
        dialog.AcceptButton = cancel;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => cancel.Focus();

        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    private static string BuildBody(bool waiting)
    {
        var parts = new List<string>();
        if (waiting)
            parts.Add(Loc.T("将先停止当前启动等待并恢复 EAAC。"));
        parts.Add(Loc.T("将结束当前正在运行的 BFV 与 EA 桌面端后台进程。"));
        parts.Add(Loc.T("正在进行的对局、主机房间和 EA 下载会中断。\n清理后，请重新点击“启动游戏”。"));
        return string.Join("\n\n", parts);
    }
}
