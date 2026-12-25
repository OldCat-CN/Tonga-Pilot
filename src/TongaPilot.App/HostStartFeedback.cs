using TongaPilot.Core;

namespace TongaPilot;

internal static class HostStartFeedback
{
    internal static void ShowRulesFailure(Control owner, ILauncherHost host, HostStartResult result)
    {
        if (result.RulesConfirmed)
            return;
        host.Log.Error("Map start command was sent, but server rules were not confirmed: " + result.RulesError!.Message);
        if (!owner.IsDisposed && host.IsFeatureUiShown)
            UiMessageBox.Show(owner,
                Loc.T("开图命令已发送，但服务器规则未获完整回读确认。房间可能正在加载，请查看运行时设置。本次操作不能确认规则已生效。"),
                Loc.T("服务器设置"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
