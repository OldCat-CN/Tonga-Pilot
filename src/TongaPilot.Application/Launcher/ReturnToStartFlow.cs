using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>
/// Coordinates the confirmed "return to launch page" flow. The caller owns the
/// final runtime cleanup and navigation, so this remains usable from any shell.
/// </summary>
public static class ReturnToStartFlow
{
    public static async Task<bool> ConfirmAndCloseTrackedGameAsync(
        IUserDialogService dialogs,
        Func<Task<BfvShutdownResult>> shutdownTrackedGameAsync)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(shutdownTrackedGameAsync);

        var confirmed = await dialogs.ConfirmAsync(
            LauncherLocalization.T("返回启动页并关闭游戏？"),
            LauncherLocalization.T(
                "将关闭由本次启动器启动的 Battlefield V，未保存的游戏进度可能丢失。\n\n" +
                "游戏无响应时会被强制结束；当前房间和房主控制也会结束。\n\n" +
                "不会结束 Steam 或 EAAC 服务。"),
            LauncherLocalization.T("关闭游戏并返回"),
            LauncherLocalization.T("取消"),
            dangerous: true).ConfigureAwait(true);
        if (!confirmed)
            return false;

        var result = await dialogs.RunBlockingProgressAsync(
            LauncherLocalization.T("正在关闭游戏…"),
            LauncherLocalization.T("正在等待 Battlefield V 退出，请稍候。"),
            shutdownTrackedGameAsync).ConfigureAwait(true);
        if (result.Succeeded)
            return true;

        await dialogs.ShowMessageAsync(
            LauncherLocalization.T("无法关闭游戏"),
            LauncherLocalization.T("无法关闭 Battlefield V。启动器将保持在当前页面，请手动退出游戏后重试。"),
            UserMessageKind.Warning).ConfigureAwait(true);
        return false;
    }
}
