using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TongaPilot.Core;

/// <summary>
/// Requests a launch through protocol URLs registered on the machine. Steam and
/// EA use their official URLs; the custom method uses a validated player URI.
/// The protocol handler creates the game; the launcher only waits for the
/// resulting bfv.exe and injects Tonga.dll.
/// </summary>
public static class BfvProcessLauncher
{
    private const int SwShowNormal = 1;

    [DllImport("shell32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr ShellExecuteA(
        IntPtr hwnd,
        string? lpOperation,
        string? lpFile,
        string? lpParameters,
        string? lpDirectory,
        int nShowCmd);

    /// <summary>
    /// Starts the selected protocol handler. Steam uses
    /// <c>steam://run/1238810</c>; EA uses <c>origin://launchgame/196216</c>;
    /// a custom launch method uses the saved custom URI. No process object is
    /// returned: the protocol handler creates the real game process later,
    /// after its own sign-in and handoff steps.
    /// </summary>
    public static void Start(
        BfvLaunchMethod method,
        string? customUri = null,
        string? launchArguments = null)
    {
        var uri = string.IsNullOrWhiteSpace(launchArguments)
            ? BfvLaunchOptions.GetUri(method, customUri)
            : BfvLaunchOptions.GetUriWithLaunchArguments(method, customUri, launchArguments);
        if (string.IsNullOrWhiteSpace(uri))
            throw new InvalidOperationException("The custom launch URI is not configured.");
        var result = ShellExecuteA(IntPtr.Zero, "open", uri, string.Empty, string.Empty, SwShowNormal);
        if (result.ToInt64() <= 32)
        {
            var code = result.ToInt64() == 0
                ? Marshal.GetLastWin32Error()
                : (int)result.ToInt64();
            throw new Win32Exception(code, $"ShellExecuteA(open) failed with code {code}.");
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
