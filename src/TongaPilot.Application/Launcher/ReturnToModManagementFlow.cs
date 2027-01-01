using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>
/// Coordinates the read-only LAN MOD list's "close game and open MOD
/// management" action. Only the launcher-tracked game is closed after
/// confirmation; the caller navigates only after the game process has fully
/// exited and the runtime/room cleanup has run.
/// </summary>
public static class ReturnToModManagementFlow
{
    private sealed record CloseGameResult(bool ShutdownSucceeded, bool GameExited);

    public static async Task<bool> ConfirmCloseAndWaitForExitAsync(
        IUserDialogService dialogs,
        Func<Task<BfvShutdownResult>> shutdownTrackedGameAsync,
        Func<Task<bool>> waitForGameExitAsync)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(shutdownTrackedGameAsync);
        ArgumentNullException.ThrowIfNull(waitForGameExitAsync);

        var confirmed = await dialogs.ConfirmAsync(
            LauncherLocalization.T("前往 MOD 管理"),
            LauncherLocalization.T(
                "需要关闭本次启动器跟踪的 Battlefield V 并返回启动页。未保存的游戏进度可能丢失。关闭后请在 MOD 管理页安装与房主一致的内容，并重新启动游戏。"),
            LauncherLocalization.T("关闭游戏并继续"),
            LauncherLocalization.T("取消"),
            dangerous: true,
            defaultCancel: true).ConfigureAwait(true);
        if (!confirmed)
            return false;

        var result = await dialogs.RunBlockingProgressAsync(
            LauncherLocalization.T("正在关闭游戏…"),
            LauncherLocalization.T("正在等待 Battlefield V 退出，请稍候。"),
            async () =>
            {
                var shutdown = await shutdownTrackedGameAsync().ConfigureAwait(true);
                if (!shutdown.Succeeded)
                    return new CloseGameResult(false, false);
                var exited = await waitForGameExitAsync().ConfigureAwait(true);
                return new CloseGameResult(true, exited);
            }).ConfigureAwait(true);

        if (!result.ShutdownSucceeded)
        {
            await dialogs.ShowMessageAsync(
                LauncherLocalization.T("前往 MOD 管理"),
                LauncherLocalization.T("无法关闭本次启动器跟踪的 Battlefield V。请手动退出游戏后重试。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return false;
        }
        if (!result.GameExited)
        {
            await dialogs.ShowMessageAsync(
                LauncherLocalization.T("前往 MOD 管理"),
                LauncherLocalization.T("游戏仍在运行。请完全退出 Battlefield V 后再重试。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return false;
        }
        return true;
    }
}
