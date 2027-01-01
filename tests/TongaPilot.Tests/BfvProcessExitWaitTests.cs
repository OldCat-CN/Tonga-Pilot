using System.Diagnostics;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static async Task BfvProcessExitWaitTests()
    {
        var probes = 0;
        var alreadyExited = await BfvProcessExitWait.WaitAsync(
            () => { probes++; return false; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
        Check(alreadyExited && probes == 1,
            "process exit wait must return true immediately when no BFV process remains");

        probes = 0;
        var exited = await BfvProcessExitWait.WaitAsync(
            () => ++probes < 3, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1));
        Check(exited && probes == 3,
            "process exit wait must poll until the BFV probe reports that the process has exited");

        probes = 0;
        var watch = Stopwatch.StartNew();
        var timedOut = await BfvProcessExitWait.WaitAsync(
            () => { probes++; return true; }, TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(5));
        watch.Stop();
        Check(!timedOut && probes >= 2 && watch.ElapsedMilliseconds >= 30,
            "process exit wait must fail after its timeout while BFV is still running");

        var canceled = false;
        try
        {
            await BfvProcessExitWait.WaitAsync(
                () => true, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(5), new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        Check(canceled, "process exit wait must honor cancellation");
    }
}
