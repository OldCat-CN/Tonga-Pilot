using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class AdminPage : AppPage
{
    private TextBox _playerBox = null!;
    private TextBox _reasonBox = null!;
    private Button _switchButton = null!;
    private Button _kickButton = null!;
    private Button _banButton = null!;
    private Label _statusLabel = null!;
    private string _statusSource = "尚未发送管理员命令。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;

    public AdminPage(ILauncherHost host)
        : base(PageIds.Admin, "管理", host)
    {
        View.AutoScroll = true;
        BuildUi();
    }

    public override void RefreshLanguage()
    {
        RefreshStatus();
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var title = new Label
        {
            Text = "管理员命令（通过当前 RCON 连接）",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(title, 0, row);
        layout.SetColumnSpan(title, 2);
        row++;

        var explanation = new Label
        {
            Text = "输入游戏内玩家名称；命令会立即影响当前服务器。本页不显示在线玩家列表。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1000, 5000),
            Margin = new Padding(0, 0, 0, 10)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        _playerBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "玩家名称"
        };
        UiFactory.AddHostRow(layout, row++, "玩家名称", _playerBox);

        _reasonBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "仅用于 kickplayer"
        };
        UiFactory.AddHostRow(layout, row++, "踢出原因（可选）", _reasonBox);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 0)
        };
        _switchButton = UiFactory.MakeSmallButton("切换队伍");
        _switchButton.Click += async (_, _) => await SendAdminCommandAsync("switchteam");
        _kickButton = UiFactory.MakeSmallButton("踢出玩家");
        _kickButton.Click += async (_, _) => await SendAdminCommandAsync("kickplayer");
        _banButton = UiFactory.MakeSmallButton("封禁玩家");
        _banButton.Click += async (_, _) => await SendAdminCommandAsync("banplayer");
        buttons.Controls.Add(_switchButton);
        buttons.Controls.Add(_kickButton);
        buttons.Controls.Add(_banButton);
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 8, 0, 0),
            Text = "尚未发送管理员命令。"
        };
        layout.Controls.Add(_statusLabel, 0, row);
        layout.SetColumnSpan(_statusLabel, 2);

        View.Controls.Add(layout);
    }

    private async Task SendAdminCommandAsync(string command)
    {
        var player = _playerBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(player))
        {
            UiMessageBox.Show(View, Loc.T("请输入玩家名称。"), Loc.T("管理员命令"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var action = command switch
        {
            "switchteam" => Loc.T("切换队伍"),
            "kickplayer" => Loc.T("踢出"),
            "banplayer" => Loc.T("封禁"),
            _ => command
        };

        var confirmationPrompt = command switch
        {
            "switchteam" => Loc.F("切换队伍玩家“{0}”？", player),
            "kickplayer" => Loc.F("踢出玩家“{0}”？", player),
            "banplayer" => Loc.F("封禁玩家“{0}”？", player),
            _ => Loc.F("{0}玩家“{1}”？", action, player)
        };

        if (UiMessageBox.Show(View, confirmationPrompt,
                Loc.T("管理员命令"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            switch (command)
            {
                case "switchteam":
                    await Host.SendRconAsync(RconCommands.SwitchTeam(player), Host.Lifetime);
                    break;
                case "kickplayer":
                    await Host.SendRconAsync(RconCommands.KickPlayer(player, _reasonBox.Text), Host.Lifetime);
                    break;
                case "banplayer":
                    await Host.SendRconAsync(RconCommands.BanPlayer(player), Host.Lifetime);
                    break;
                default:
                    return;
            }

            Host.Log.Info($"Admin command sent: {command}, player='{player}'.");
            SetStatus("{0:HH:mm:ss} 已发送 {1}：{2}", UiTheme.Success, DateTime.Now, action, player);
        }
        catch (Exception ex)
        {
            Host.Log.Error($"Admin command failed ({command}): {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}失败", UiTheme.Error, DateTime.Now, action);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("管理员命令"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetStatus(string source, Color color, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusColor = color;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;
        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.ForeColor = _statusColor;
    }
}
