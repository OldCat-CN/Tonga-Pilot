using System.Drawing;

namespace TongaPilot;

internal sealed record BotCountChoice(int Count, int TeamId);

internal static class BotManagementDialogs
{
    public static DialogResult ShowInstall(
        IWin32Window owner, string instance, bool updating, bool legacyBridge)
    {
        var action = updating ? "更新人机插件" : "安装人机插件";
        var online = updating ? "联网更新" : "联网安装";
        var body = legacyBridge
            ? Loc.F(
                "检测到旧版人机插件，尚不支持按数量和阵营移除 Bot。\n\n目标游戏目录：{0}\n{1}会检查并按需更新本地上游基线，再生成适配插件并安装；使用随附版会跳过联网检查，直接从本地基线生成适配插件并安装。\n配置、数据和其他模组登记会保留；完成后下次启动游戏时生效。",
                instance, Loc.T(online))
            : Loc.F(
                "目标游戏目录：{0}\n{1}会检查并按需更新本地上游基线，再生成适配插件并安装；使用随附版会跳过联网检查，直接从本地基线生成适配插件并安装。\n配置、数据和其他模组登记会保留；完成后下次启动游戏时生效。",
                instance, Loc.T(online));
        return UiMessageBox.Show(owner, body, Loc.T(action), MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question, (Loc.T(online), Loc.T("使用随附版")));
    }

    public static BotCountChoice? ShowAdd(IWin32Window owner) =>
        Show(owner, "新增 Bot", "新增后更新本局补员目标，受 Bot 总数上限限制。均衡时优先补充人少的一方。");

    public static BotCountChoice? ShowRemove(IWin32Window owner) =>
        Show(owner, "移除 Bot", "只移除 Bot，并降低本局补员目标。均衡时优先从人数较多的一方移除。");

    private static BotCountChoice? Show(IWin32Window owner, string action, string hint)
    {
        using var dialog = new HudDialog(owner, Loc.T(action), new Size(450, 260));
        var layout = MakeLayout();
        layout.Controls.Add(MakeLabel(hint, UiTheme.TextMuted), 0, 0);

        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var count = UiFactory.MakeNumeric(1, 32);
        var team = new HudComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 230,
            Anchor = AnchorStyles.Left,
            Margin = count.Margin
        };
        // The indexes are the bridge's team IDs in both languages.
        team.Items.AddRange(new object[]
        {
            Loc.T("均衡分配"), Loc.T("同盟国"), Loc.T("轴心国")
        });
        team.SelectedIndex = 0;
        fields.Controls.Add(MakeLabel("数量", UiTheme.TextSecondary), 0, 0);
        fields.Controls.Add(count, 1, 0);
        fields.Controls.Add(MakeLabel("目标队伍", UiTheme.TextSecondary), 0, 1);
        fields.Controls.Add(team, 1, 1);
        layout.Controls.Add(fields, 0, 1);

        layout.Controls.Add(BuildFooter(dialog, action), 0, 2);
        dialog.Content.Controls.Add(layout);
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? new BotCountChoice((int)count.Value, team.SelectedIndex)
            : null;
    }

    private static TableLayoutPanel MakeLayout()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(8, 8, 8, 0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return layout;
    }

    private static Label MakeLabel(string text, Color color) => new()
    {
        Text = Loc.T(text),
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        ForeColor = color,
        BackColor = Color.Transparent,
        Margin = new Padding(0, 3, 0, 6)
    };

    private static FlowLayoutPanel BuildFooter(HudDialog dialog, string confirmText)
    {
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 0)
        };
        var confirm = UiFactory.MakeActionButton(Loc.T(confirmText));
        confirm.DialogResult = DialogResult.OK;
        var cancel = UiFactory.MakeSmallButton(Loc.T("取消"));
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(confirm);
        footer.Controls.Add(cancel);
        dialog.AcceptButton = confirm;
        dialog.CancelButton = cancel;
        return footer;
    }
}
