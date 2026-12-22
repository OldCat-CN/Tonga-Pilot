using System;
using System.Drawing;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Standalone server-rules page. All editing behavior lives in the reusable
/// <see cref="ServerSettingsPanel"/> that is also embedded beside the online
/// and LAN room setup forms.
/// </summary>
internal sealed class ServerSettingsPage : AppPage
{
    private readonly ServerSettingsPanel _panel;

    public ServerSettingsPage(ILauncherHost host)
        : base(PageIds.ServerSettings, "服务器设置", host)
    {
        _panel = new ServerSettingsPanel(host, compact: false)
        {
            Dock = DockStyle.Fill
        };
        View.AutoScroll = false;
        View.Controls.Add(_panel);
    }

    public override bool CanEnter(out string? blockedReason)
    {
        if (Host.RoomSession.Current is not null || Host.LanSession.Current is not null)
        {
            blockedReason = null;
            return true;
        }

        blockedReason = Loc.T("服务器设置页仅房主可以进入；请先创建并主持在线或局域网房间。");
        return false;
    }

    public override void OnActivated() => _panel.OnActivated();

    public override void OnDeactivated() => _panel.OnDeactivated();

    public override void OnFeatureAccessChanged(bool granted) => _panel.OnFeatureAccessChanged(granted);

    public override void BindFromSettings() => _panel.BindFromSettings();

    public override void RefreshLanguage() => _panel.RefreshLanguage();

    public override bool ConfirmClose() => _panel.ConfirmClose();

    public override void Dispose() => _panel.Dispose();
}
