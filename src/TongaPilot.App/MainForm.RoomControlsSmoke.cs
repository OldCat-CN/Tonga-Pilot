using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private void VerifyRoomControlActions()
    {
        var originalLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            foreach (var language in new[] { LauncherLocalization.SimplifiedChinese, LauncherLocalization.English })
            {
                LauncherLocalization.SetLanguage(language);
                using var online = new OnlineRoomPage(this);
                using var onlineView = online.View;
                using var lan = new LanRoomPage(this);
                using var lanView = lan.View;
                foreach (var view in new Control[] { onlineView, lanView })
                {
                    UiLocalization.Apply(view);
                    var controls = RoomControlDescendants(view).ToArray();
                    var buttons = controls.OfType<Button>().ToArray();
                    if (buttons.Count(button => button.Text == Loc.T("开始下一回合")) != 1 ||
                        buttons.Any(button => button.Text is "开始地图" or "更新运行中设置" or "立即禁用准备阶段" or
                            "Start Map" or "Update Running Server Settings" or "Disable Pre-Round Now"))
                        throw new InvalidOperationException("Room controls must expose the revised round actions.");
                    if (buttons.Any(button => button.Text is "重启当前回合" or "Restart Current Round"))
                        throw new InvalidOperationException("Room controls must not expose the restart-round button.");
                    if (controls.OfType<CheckBox>().Count(check => check.Text == Loc.T("禁用准备阶段")) != 1)
                        throw new InvalidOperationException("The pre-round mode flag must remain available.");
                    if (buttons.Any(button => button.Text is "重新同步队伍" or "Resync Teams"))
                        throw new InvalidOperationException("Room controls must not expose the team resynchronization button.");
                }

                foreach (var compact in new[] { false, true })
                {
                    using var panel = new ServerSettingsPanel(this, compact);
                    UiLocalization.Apply(panel);
                    panel.RefreshLanguage();
                    var controls = RoomControlDescendants(panel).ToArray();
                    var buttons = controls.OfType<Button>().ToArray();
                    if (buttons.Count(button => button.Text == Loc.T("载入当前配置")) != 1 ||
                        buttons.Any(button => button.Text is "应用到主机" or "Apply to Host" or "重新载入" or "Reload"))
                        throw new InvalidOperationException("Server settings must expose saved configuration actions only.");
                    if (!controls.OfType<CheckBox>().Any(check => check.Text == Loc.T("手动枪机卡宾枪")))
                        throw new InvalidOperationException("Server settings must use the updated carbine translation.");
                }
            }
        }
        finally
        {
            LauncherLocalization.SetLanguage(originalLanguage);
        }
    }

    private static IEnumerable<Control> RoomControlDescendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in RoomControlDescendants(child))
                yield return descendant;
        }
    }
}
