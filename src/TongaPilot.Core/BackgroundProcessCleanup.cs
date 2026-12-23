using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace TongaPilot.Core;

public enum BackgroundProcessTermination
{
    Terminated,
    AlreadyExited,
    Failed
}

public sealed record BackgroundProcessInfo(string Name, int Id, int SessionId);

public sealed record BackgroundProcessCleanupItem(
    string Name,
    int Id,
    BackgroundProcessTermination Outcome,
    string? Error);

public sealed record BackgroundServiceStopResult(bool Found, bool Stopped, string? Error)
{
    public bool Succeeded => Error is null && (!Found || Stopped);
}

public sealed record BackgroundProcessCleanupResult(
    IReadOnlyList<BackgroundProcessCleanupItem> Processes,
    BackgroundServiceStopResult Service)
{
    public int FailedProcessCount =>
        Processes.Count(item => item.Outcome == BackgroundProcessTermination.Failed);

    public bool HadTargets => Processes.Count > 0 || Service.Found;

    public bool Succeeded => FailedProcessCount == 0 && Service.Succeeded;
}

/// <summary>
/// Platform seam for the launch-chain cleanup. The real implementation only
/// touches the explicit BFV/EA allowlist; tests can supply a fake.
/// </summary>
public interface IBackgroundProcessCleanupPlatform
{
    IReadOnlyList<BackgroundProcessInfo> GetProcesses();

    BackgroundProcessTermination TryTerminate(BackgroundProcessInfo process, out string? error);

    BackgroundServiceStopResult TryStopService(string serviceName);
}

/// <summary>
/// Cleans up the BFV/EA launch chain after the user explicitly asks the
/// launcher to recover from repeated or stalled launches. This is never an
/// automatic action. Steam and EA AntiCheat are deliberately outside the
/// target list; the EA background service is stopped through the Windows
/// Service Control Manager rather than killed as an arbitrary process.
/// </summary>
public static class BackgroundProcessCleanup
{
    public const string EaBackgroundServiceName = "EABackgroundService";

    private static readonly string[] TargetNames =
    {
        "bfv",
        "EADesktop",
        "EASteamLauncher",
        "EASteamAuthHelper",
        "EALaunchHelper",
        "EALauncher"
    };

    public static IReadOnlyList<string> TargetProcessNames { get; } = Array.AsReadOnly(TargetNames);

    private static readonly HashSet<string> TargetNameSet =
        new(TargetNames, StringComparer.OrdinalIgnoreCase);

    public static bool IsCleanupTargetProcessName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && TargetNameSet.Contains(name.Trim());

    /// <summary>
    /// Filters target processes to the current interactive session. Keeping
    /// this as a pure function makes the allowlist and session boundary
    /// testable without touching real processes.
    /// </summary>
    public static IReadOnlyList<BackgroundProcessInfo> SelectTargets(
        IEnumerable<BackgroundProcessInfo> processes,
        int sessionId)
    {
        if (processes is null)
            throw new ArgumentNullException(nameof(processes));

        return processes
            .Where(process => process is not null &&
                              process.SessionId == sessionId &&
                              IsCleanupTargetProcessName(process.Name))
            .OrderBy(process => TargetPriority(process.Name))
            .ThenBy(process => process.Id)
            .ToList();
    }

    public static BackgroundProcessCleanupResult Clean(CancellationToken cancellationToken = default) =>
        Clean(new WindowsBackgroundProcessCleanupPlatform(), cancellationToken);

    public static BackgroundProcessCleanupResult Clean(
        IBackgroundProcessCleanupPlatform platform,
        CancellationToken cancellationToken = default)
    {
        if (platform is null)
            throw new ArgumentNullException(nameof(platform));

        var processes = (platform.GetProcesses() ?? Array.Empty<BackgroundProcessInfo>())
            .Where(process => process is not null && IsCleanupTargetProcessName(process.Name))
            .OrderBy(process => TargetPriority(process.Name))
            .ThenBy(process => process.Id)
            .ToList();

        var results = new List<BackgroundProcessCleanupItem>(processes.Count);
        foreach (var process in processes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BackgroundProcessTermination outcome;
            string? error = null;
            try
            {
                outcome = platform.TryTerminate(process, out error);
            }
            catch (Exception ex)
            {
                outcome = BackgroundProcessTermination.Failed;
                error = ex.Message;
            }

            if (outcome is not (BackgroundProcessTermination.Terminated or
                BackgroundProcessTermination.AlreadyExited or
                BackgroundProcessTermination.Failed))
            {
                outcome = BackgroundProcessTermination.Failed;
                error ??= "The process termination result was not recognized.";
            }

            results.Add(new BackgroundProcessCleanupItem(process.Name, process.Id, outcome, error));
        }

        cancellationToken.ThrowIfCancellationRequested();
        BackgroundServiceStopResult service;
        try
        {
            service = platform.TryStopService(EaBackgroundServiceName)
                ?? new BackgroundServiceStopResult(false, false, "The service stop returned no result.");
        }
        catch (Exception ex)
        {
            service = new BackgroundServiceStopResult(false, false, ex.Message);
        }

        return new BackgroundProcessCleanupResult(results, service);
    }

    private static int TargetPriority(string name)
    {
        for (var i = 0; i < TargetNames.Length; i++)
        {
            if (string.Equals(TargetNames[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return int.MaxValue;
    }

    private sealed class WindowsBackgroundProcessCleanupPlatform : IBackgroundProcessCleanupPlatform
    {
        public IReadOnlyList<BackgroundProcessInfo> GetProcesses()
        {
            var sessionId = GetCurrentSessionId();
            if (sessionId < 0)
                return Array.Empty<BackgroundProcessInfo>();

            var candidates = new List<BackgroundProcessInfo>();
            try
            {
                foreach (var process in Process.GetProcesses())
                {
                    try
                    {
                        if (process.Id == Environment.ProcessId)
                            continue;
                        var name = process.ProcessName;
                        if (!IsCleanupTargetProcessName(name))
                            continue;
                        candidates.Add(new BackgroundProcessInfo(name, process.Id, process.SessionId));
                    }
                    catch
                    {
                        // Ignore processes that disappear or deny inspection
                        // while the list is being enumerated.
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
            catch
            {
                // Return whatever was observed; the caller reports failures.
            }

            return SelectTargets(candidates, sessionId);
        }

        public BackgroundProcessTermination TryTerminate(
            BackgroundProcessInfo process,
            out string? error)
        {
            error = null;
            try
            {
                using var target = Process.GetProcessById(process.Id);
                if (!string.Equals(target.ProcessName, process.Name, StringComparison.OrdinalIgnoreCase))
                    return BackgroundProcessTermination.AlreadyExited;
                if (target.HasExited)
                    return BackgroundProcessTermination.AlreadyExited;

                target.Kill(entireProcessTree: false);
                if (target.WaitForExit(3000))
                    return BackgroundProcessTermination.Terminated;

                if (target.HasExited)
                    return BackgroundProcessTermination.Terminated;

                error = "The process did not exit within 3 seconds after termination.";
                return BackgroundProcessTermination.Failed;
            }
            catch (ArgumentException)
            {
                return BackgroundProcessTermination.AlreadyExited;
            }
            catch (InvalidOperationException)
            {
                return BackgroundProcessTermination.AlreadyExited;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return BackgroundProcessTermination.Failed;
            }
        }

        public BackgroundServiceStopResult TryStopService(string serviceName) =>
            WindowsServiceControl.TryStop(serviceName);

        private static int GetCurrentSessionId()
        {
            try
            {
                using var current = Process.GetCurrentProcess();
                return current.SessionId;
            }
            catch
            {
                return -1;
            }
        }
    }

    private static class WindowsServiceControl
    {
        private const uint ScManagerConnect = 0x0001;
        private const uint ServiceQueryStatus = 0x0004;
        private const uint ServiceStop = 0x0020;
        private const uint ServiceControlStop = 0x00000001;
        private const uint ServiceStopped = 0x00000001;
        private const uint ServiceStopPending = 0x00000003;
        private const int ErrorServiceDoesNotExist = 1060;
        private const int ErrorServiceNotActive = 1062;

        [StructLayout(LayoutKind.Sequential)]
        private struct ServiceStatus
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenSCManager(
            string? machineName,
            string? databaseName,
            uint desiredAccess);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenService(
            IntPtr serviceControlManager,
            string serviceName,
            uint desiredAccess);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool QueryServiceStatus(
            IntPtr service,
            out ServiceStatus status);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool ControlService(
            IntPtr service,
            uint control,
            out ServiceStatus status);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr service);

        public static BackgroundServiceStopResult TryStop(string serviceName)
        {
            var manager = OpenSCManager(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero)
                return new(false, false, FormatError("OpenSCManager", Marshal.GetLastWin32Error()));

            var service = IntPtr.Zero;
            try
            {
                service = OpenService(manager, serviceName, ServiceQueryStatus | ServiceStop);
                if (service == IntPtr.Zero)
                {
                    var error = Marshal.GetLastWin32Error();
                    return error == ErrorServiceDoesNotExist
                        ? new BackgroundServiceStopResult(false, true, null)
                        : new BackgroundServiceStopResult(false, false, FormatError("OpenService", error));
                }

                if (!QueryServiceStatus(service, out var status))
                    return new(true, false, FormatError("QueryServiceStatus", Marshal.GetLastWin32Error()));

                if (status.CurrentState == ServiceStopped)
                    return new(true, true, null);

                if (status.CurrentState != ServiceStopPending &&
                    !ControlService(service, ServiceControlStop, out status))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorServiceNotActive)
                        return new(true, false, FormatError("ControlService", error));

                    if (QueryServiceStatus(service, out status) &&
                        status.CurrentState == ServiceStopped)
                        return new(true, true, null);
                }

                var deadline = Environment.TickCount64 + 5000;
                while (Environment.TickCount64 < deadline)
                {
                    if (!QueryServiceStatus(service, out status))
                        return new(true, false, FormatError("QueryServiceStatus", Marshal.GetLastWin32Error()));
                    if (status.CurrentState == ServiceStopped)
                        return new(true, true, null);
                    Thread.Sleep(200);
                }

                return new(true, false, "The EA background service did not stop within 5 seconds.");
            }
            finally
            {
                if (service != IntPtr.Zero)
                    CloseServiceHandle(service);
                CloseServiceHandle(manager);
            }
        }

        private static string FormatError(string operation, int error) =>
            $"{operation} failed (Win32 {error}): {new Win32Exception(error).Message}";
    }
}
