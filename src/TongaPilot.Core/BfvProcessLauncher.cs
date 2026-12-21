using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace TongaPilot.Core;

/// <summary>
/// Launches BFV with the same shell call as TONGA's client Start Game button.
/// The original passes an empty working directory and SW_HIDE to ShellExecuteA;
/// the hidden direct bfv.exe only triggers the distribution platform's normal
/// launch chain, after which BFV appears under Steam/EA and TONGA injects.
/// </summary>
public static class BfvProcessLauncher
{
    private const int SwHide = 0;

    [DllImport("shell32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr ShellExecuteA(
        IntPtr hwnd,
        string? lpOperation,
        string? lpFile,
        string? lpParameters,
        string? lpDirectory,
        int nShowCmd);

    /// <summary>
    /// Mirrors TONGA's <c>ShellExecuteA(0, "open", bfv.exe, "", "", 0)</c>.
    /// No process object is returned: the directly started bfv.exe is a hidden
    /// handoff process that exits and is replaced by the distribution
    /// platform's real game process.
    /// </summary>
    public static void StartLikeTonga(string bfvPath)
    {
        if (!File.Exists(bfvPath))
            throw new FileNotFoundException("bfv.exe was not found.", bfvPath);

        var result = ShellExecuteA(IntPtr.Zero, "open", bfvPath, string.Empty, string.Empty, SwHide);
        if (result.ToInt64() <= 32)
        {
            var code = result.ToInt64() == 0
                ? Marshal.GetLastWin32Error()
                : (int)result.ToInt64();
            throw new Win32Exception(code, $"ShellExecuteA(open, bfv.exe, SW_HIDE) failed with code {code}.");
        }
    }

    public static Process? WaitForRunning(TimeSpan timeout, int? excludePid = null, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var running = BfvLocator.FindRunning();
            if (running is not null && running.Pid != excludePid)
            {
                try
                {
                    return Process.GetProcessById(running.Pid);
                }
                catch
                {
                    // It disappeared between enumeration and lookup; keep polling.
                }
            }

            log?.Invoke("Waiting for bfv.exe...");
            Thread.Sleep(500);
        }

        return null;
    }
}
