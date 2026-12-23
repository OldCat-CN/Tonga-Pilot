using System;
using System.Drawing;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Small HUD selection dialog for the two supported BFV launch entries. The
/// read-only field shows the exact protocol URI that will be passed to the
/// installed Steam/EA client. Confirming starts the game; closing cancels.
/// </summary>
internal static class LaunchMethodDialog
{
    public static BfvLaunchMethod? Show(
        IWin32Window owner,
        BfvLaunchMethod current,
        bool steamAvailable)
    {
        using var dialog = new HudDialog(owner, Loc.T("选择启动方式"), new Size(500, 250));
        dialog.DefaultCloseResult = DialogResult.Cancel;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Color.Transparent,
            Padding = new Padding(8, 8, 8, 0),
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var radios = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 12)
        };
        var steam = new UiRadioButton
        {
            Text = "Steam",
            AutoSize = true,
            Enabled = steamAvailable,
            Checked = steamAvailable && current == BfvLaunchMethod.Steam,
            Margin = new Padding(0, 0, 28, 0)
        };
        var ea = new UiRadioButton
        {
            Text = "EA",
            AutoSize = true,
            Checked = !steamAvailable || current == BfvLaunchMethod.Ea,
            Margin = new Padding(0, 0, 28, 0)
        };
        radios.Controls.Add(steam);
        radios.Controls.Add(ea);
        layout.Controls.Add(radios, 0, 0);

        var uri = new UiTextBox
        {
            ReadOnly = true,
            TabStop = false,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(uri, 0, 1);

        var note = new Label
        {
            Text = steamAvailable ? string.Empty : Loc.T("未检测到 Steam 版 BFV，无法选择 Steam 启动。"),
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8)
        };
        note.Visible = !steamAvailable;
        layout.Controls.Add(note, 0, 2);

        var footer = new FlowLayoutPanel
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 0)
        };
        var start = UiFactory.MakeActionButton(Loc.T("启动游戏"));
        start.DialogResult = DialogResult.OK;
        var cancel = UiFactory.MakeSmallButton(Loc.T("取消"));
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(start);
        footer.Controls.Add(cancel);
        layout.Controls.Add(footer, 0, 3);
        dialog.Content.Controls.Add(layout);
        dialog.AcceptButton = start;
        dialog.CancelButton = cancel;

        void SyncUri()
        {
            var selected = steam.Checked && steamAvailable
                ? BfvLaunchMethod.Steam
                : BfvLaunchMethod.Ea;
            uri.Text = BfvLaunchOptions.GetUri(selected);
        }

        steam.CheckedChanged += (_, _) => SyncUri();
        ea.CheckedChanged += (_, _) => SyncUri();
        SyncUri();
        UiTheme.ApplyToPage(dialog);
        dialog.Shown += (_, _) => (steam.Checked ? steam : ea).Focus();

        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return null;

        return steam.Checked && steamAvailable ? BfvLaunchMethod.Steam : BfvLaunchMethod.Ea;
    }
}
