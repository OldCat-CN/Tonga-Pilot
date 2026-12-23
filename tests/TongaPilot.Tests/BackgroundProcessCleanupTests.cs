using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task BackgroundProcessCleanupTests()
    {
        Check(BackgroundProcessCleanup.IsCleanupTargetProcessName("bfv"), "bfv must be a cleanup target");
        foreach (var name in new[]
                 {
                     "EADesktop", "EASteamLauncher", "EASteamAuthHelper", "EALaunchHelper", "EALauncher"
                 })
        {
            Check(BackgroundProcessCleanup.IsCleanupTargetProcessName(name),
                $"{name} must be a cleanup target");
        }

        foreach (var name in new[]
                 {
                     "EAAntiCheatService", "EAAntiCheat.GameServiceLauncher", "EasyAntiCheat",
                     "Steam", "steamwebhelper", "TongaPilotLauncher"
                 })
        {
            Check(!BackgroundProcessCleanup.IsCleanupTargetProcessName(name),
                $"{name} must never be a cleanup target");
        }

        Check(BackgroundProcessCleanup.TargetProcessNames.Contains("bfv") &&
              !BackgroundProcessCleanup.TargetProcessNames.Contains("steam") &&
              !BackgroundProcessCleanup.TargetProcessNames.Contains("EAAntiCheatService"),
            "cleanup allowlist leaked a protected process");

        var candidates = new[]
        {
            new BackgroundProcessInfo("bfv", 10, 100),
            new BackgroundProcessInfo("EADesktop", 20, 100),
            new BackgroundProcessInfo("EADesktop", 21, 200),
            new BackgroundProcessInfo("EAAntiCheatService", 30, 100),
            new BackgroundProcessInfo("steamwebhelper", 40, 100),
            new BackgroundProcessInfo("EASteamLauncher", 50, 100)
        };
        var selected = BackgroundProcessCleanup.SelectTargets(candidates, 100);
        Check(selected.Select(process => process.Id).SequenceEqual(new[] { 10, 20, 50 }),
            "cleanup must keep only allowlisted processes in the current session and preserve recovery order");

        var fake = new FakeCleanupPlatform();
        fake.Processes.AddRange(new[]
        {
            new BackgroundProcessInfo("bfv", 10, 100),
            new BackgroundProcessInfo("EADesktop", 20, 100),
            new BackgroundProcessInfo("EAAntiCheatService", 30, 100)
        });

        var result = BackgroundProcessCleanup.Clean(fake);
        Check(result.Succeeded, "fake cleanup should succeed");
        Check(fake.TerminatedIds.SequenceEqual(new[] { 10, 20 }),
            "cleanup must terminate only BFV/EA targets, not protected processes");
        Check(fake.ServiceCalls == 1 &&
              fake.LastServiceName == BackgroundProcessCleanup.EaBackgroundServiceName,
            "cleanup must stop the EA background service through the service seam");
        Check(result.HadTargets, "cleanup with targets must report that work existed");

        var failing = new FakeCleanupPlatform
        {
            ServiceResult = new BackgroundServiceStopResult(true, false, "service access denied")
        };
        failing.Processes.Add(new BackgroundProcessInfo("bfv", 70, 100));
        failing.FailIds.Add(70);
        var failed = BackgroundProcessCleanup.Clean(failing);
        Check(!failed.Succeeded, "failed cleanup must not report success");
        Check(failed.FailedProcessCount == 1 &&
              failed.Processes.Single().Outcome == BackgroundProcessTermination.Failed,
            "failed process termination must be reported");
        Check(!failed.Service.Succeeded, "failed service stop must be reported");

        Check(new BackgroundServiceStopResult(false, false, null).Succeeded,
            "a missing service is already clean");
        Check(!new BackgroundServiceStopResult(false, false, "open failed").Succeeded,
            "a service access error must fail");

        return Task.CompletedTask;
    }

    private sealed class FakeCleanupPlatform : IBackgroundProcessCleanupPlatform
    {
        public List<BackgroundProcessInfo> Processes { get; } = new();
        public HashSet<int> FailIds { get; } = new();
        public List<int> TerminatedIds { get; } = new();
        public BackgroundServiceStopResult ServiceResult { get; set; } = new(true, true, null);
        public int ServiceCalls { get; private set; }
        public string? LastServiceName { get; private set; }

        public IReadOnlyList<BackgroundProcessInfo> GetProcesses() => Processes;

        public BackgroundProcessTermination TryTerminate(
            BackgroundProcessInfo process,
            out string? error)
        {
            if (FailIds.Contains(process.Id))
            {
                error = "termination denied";
                return BackgroundProcessTermination.Failed;
            }

            TerminatedIds.Add(process.Id);
            error = null;
            return BackgroundProcessTermination.Terminated;
        }

        public BackgroundServiceStopResult TryStopService(string serviceName)
        {
            ServiceCalls++;
            LastServiceName = serviceName;
            return ServiceResult;
        }
    }
}
