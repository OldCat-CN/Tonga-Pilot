using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private bool _exitConfirmationPassed;
    private bool _exitGameShutdownInProgress;

    private bool HasRunningTrackedGame()
    {
        var game = _game;
        if (game is null)
            return false;
        if (HasProcessExited(game))
        {
            SetTrackedGame(null);
            return false;
        }

        return true;
    }

    private async Task ShutdownTrackedGameAndCloseAsync()
    {
        var game = _game;
        try
        {
            if (game is null || HasProcessExited(game))
            {
                CompleteExitAfterGameShutdown();
                return;
            }

            _log.Info($"User confirmed launcher exit; closing tracked BFV PID {game.Id} before shutdown.");
            var target = BfvGameShutdown.TryCapture(game, out var captureError);
            BfvShutdownResult result;
            if (target is null)
            {
                result = new BfvShutdownResult(
                    BfvShutdownOutcome.Failed,
                    captureError ?? "The tracked BFV process could not be accessed.");
            }
            else
            {
                result = await GameShutdownProgressDialog.RunAsync(this, target);
            }

            if (result.Succeeded || HasProcessExited(game))
            {
                _log.Info($"Tracked BFV exited before the launcher ({result.Outcome}).");
                CompleteExitAfterGameShutdown();
                return;
            }

            _log.Warn($"Could not close BFV before launcher exit ({result.Outcome}): {result.Error}");
            _exitGameShutdownInProgress = false;
            if (!_closing && !IsDisposed)
            {
                UiMessageBox.Show(this,
                    Loc.T("无法关闭 Battlefield V。启动器将保持打开，请手动退出游戏后重试。"),
                    Loc.T("无法关闭游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Closing the tracked BFV process failed: " + ex.Message);
            _exitGameShutdownInProgress = false;
            if (!_closing && !IsDisposed)
            {
                UiMessageBox.Show(this,
                    Loc.T("无法关闭 Battlefield V。启动器将保持打开，请手动退出游戏后重试。"),
                    Loc.T("无法关闭游戏"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void CompleteExitAfterGameShutdown()
    {
        _exitGameShutdownInProgress = false;
        _exitConfirmationPassed = true;
        if (!_closing && !IsDisposed)
            Close();
    }
}
