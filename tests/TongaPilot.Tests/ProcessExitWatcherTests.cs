using System.Diagnostics;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ProcessExitWatcherTests()
    {
        using var watcher = new ProcessExitWatcher();
        Process? process = null;
        try
        {
            using var exited = new ManualResetEventSlim(false);
            var notificationCount = 0;
            var notifiedPid = 0;
            watcher.Exited += pid =>
            {
                Interlocked.Increment(ref notificationCount);
                notifiedPid = pid;
                exited.Set();
            };

            process = StartDelayedTestProcess(2);
            var pid = process.Id;
            Check(watcher.Watch(process), "process-exit notifications could not be armed");
            Check(watcher.WatchedPid == pid, "the watcher did not retain the tracked PID");
            Check(exited.Wait(TimeSpan.FromSeconds(10)),
                "the process-exit notification did not arrive");
            Check(notifiedPid == pid, "the process-exit notification reported another PID");
            Check(watcher.PollForExit(), "the exit fallback check did not report the exited process");
            Thread.Sleep(100);
            Check(Volatile.Read(ref notificationCount) == 1,
                "the process-exit notification was raised more than once");
            Check(!watcher.Watch(null) && watcher.WatchedPid is null,
                "clearing the watcher did not release the tracked process");
        }
        finally
        {
            DisposeTestProcess(process);
        }

        using (var alreadyExitedWatcher = new ProcessExitWatcher())
        {
            using var exitedProcess = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/d /c exit 0",
                UseShellExecute = false,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Could not start the short-lived test process.");
            alreadyExitedWatcher.Exited += _ => { };
            var startedPid = exitedProcess.Id;
            exitedProcess.WaitForExit(5000);
            Check(exitedProcess.HasExited, "the immediate-exit test process is still running");

            try
            {
                // Arming notifications on a process that already exited may
                // throw; the synchronous fallback must still detect the exit.
                alreadyExitedWatcher.Watch(exitedProcess);
            }
            catch
            {
            }
            Check(alreadyExitedWatcher.WatchedPid == startedPid,
                "the already-exited process was not retained for polling");
            Check(alreadyExitedWatcher.PollForExit(),
                "the exit fallback did not detect an already-exited process");
        }

        using (var clearedWatcher = new ProcessExitWatcher())
        {
            Process? clearedProcess = null;
            try
            {
                var staleNotifications = 0;
                clearedWatcher.Exited += _ => Interlocked.Increment(ref staleNotifications);
                clearedProcess = StartDelayedTestProcess(3);
                clearedWatcher.Watch(clearedProcess);
                clearedWatcher.Clear();
                Check(clearedWatcher.WatchedPid is null, "the cleared watcher retained its PID");
                Check(clearedProcess.WaitForExit(10000),
                    "the process used for the cleared-watcher test did not exit");
                Thread.Sleep(100);
                Check(Volatile.Read(ref staleNotifications) == 0,
                    "a cleared watcher delivered a stale process-exit notification");
            }
            finally
            {
                DisposeTestProcess(clearedProcess);
            }
        }

        return Task.CompletedTask;
    }

    private static Process StartDelayedTestProcess(int pingCount)
    {
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /c ping -n {pingCount} 127.0.0.1 >nul",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        }) ?? throw new InvalidOperationException("Could not start the delayed test process.");
        return process;
    }

    private static void DisposeTestProcess(Process? process)
    {
        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
        }
        try { process.WaitForExit(5000); } catch { }
        process.Dispose();
    }
}
