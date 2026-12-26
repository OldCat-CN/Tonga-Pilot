using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal static class GameShutdownProgressDialog
{
    public static async Task<BfvShutdownResult> RunAsync(
        IWin32Window owner,
        IBfvShutdownProcess process)
    {
        await Task.Yield();
        var result = new BfvShutdownResult(
            BfvShutdownOutcome.Failed,
            "The game shutdown dialog closed before the shutdown operation completed.");
        using var dialog = new HudDialog(
            owner,
            Loc.T("正在关闭游戏…"),
            new Size(540, 208),
            UiTheme.Accent);
        dialog.DefaultCloseResult = DialogResult.Cancel;
        dialog.AllowClose = false;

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

        var caption = new Label
        {
            Text = Loc.T("正在关闭游戏…"),
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SubtitleFont,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(2, 4, 2, 0),
            UseMnemonic = false
        };
        var detail = new Label
        {
            Text = Loc.T("正在等待 Battlefield V 退出，请稍候。"),
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 30,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.BodyFont,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(2, 0, 2, 12),
            UseMnemonic = false
        };
        var progress = new HudProgressBar
        {
            Dock = DockStyle.Fill,
            AccessibleName = Loc.T("正在关闭游戏…"),
            Margin = new Padding(2, 5, 2, 4)
        };

        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(detail, 0, 1);
        layout.Controls.Add(progress, 0, 2);
        dialog.Content.Controls.Add(layout);
        dialog.Shown += async (_, _) =>
        {
            progress.SetProgress(null, true);
            try
            {
                result = await BfvGameShutdown.CloseAsync(process);
            }
            catch (Exception ex)
            {
                result = new BfvShutdownResult(BfvShutdownOutcome.Failed, ex.Message);
            }
            finally
            {
                dialog.AllowClose = true;
                progress.Stop();
                if (!dialog.IsDisposed)
                    dialog.Close();
            }
        };

        dialog.ShowDialog(owner);
        return result;
    }
}
