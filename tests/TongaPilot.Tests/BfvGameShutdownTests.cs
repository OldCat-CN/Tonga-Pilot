using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static async Task BfvGameShutdownTests()
    {
        var gracefulTimeout = TimeSpan.FromSeconds(7);
        var terminationTimeout = TimeSpan.FromSeconds(3);

        var alreadyExited = new FakeShutdownProcess { HasExited = true };
        var already = await BfvGameShutdown.CloseAsync(alreadyExited, gracefulTimeout, terminationTimeout);
        Check(already.Outcome == BfvShutdownOutcome.AlreadyExited && already.Succeeded,
            "an already exited BFV process must be reported as clean");
        Check(alreadyExited.CloseCalls == 0 && alreadyExited.TerminateCalls == 0,
            "an already exited BFV process must not be closed or terminated");

        var graceful = new FakeShutdownProcess();
        graceful.WaitResults.Enqueue(true);
        var gracefulResult = await BfvGameShutdown.CloseAsync(graceful, gracefulTimeout, terminationTimeout);
        Check(gracefulResult.Outcome == BfvShutdownOutcome.ClosedGracefully && gracefulResult.Succeeded,
            "a normal BFV window close must complete without force termination");
        Check(graceful.CloseCalls == 1 && graceful.TerminateCalls == 0,
            "the normal close path must only request the window close");
        Check(graceful.Waits.Count == 1 && graceful.Waits[0] == gracefulTimeout,
            "the graceful wait must use the configured timeout");

        var forced = new FakeShutdownProcess();
        forced.WaitResults.Enqueue(false);
        forced.WaitResults.Enqueue(true);
        var forcedResult = await BfvGameShutdown.CloseAsync(forced, gracefulTimeout, terminationTimeout);
        Check(forcedResult.Outcome == BfvShutdownOutcome.Terminated && forcedResult.Succeeded,
            "BFV must be terminated after the graceful close wait expires");
        Check(forced.CloseCalls == 1 && forced.TerminateCalls == 1,
            "the fallback path must first request a normal close and then terminate");
        Check(forced.Waits.Count == 2 && forced.Waits[0] == gracefulTimeout &&
              forced.Waits[1] == terminationTimeout,
            "force termination must wait with the configured termination timeout");

        var noWindow = new FakeShutdownProcess { CloseResult = false };
        noWindow.WaitResults.Enqueue(true);
        var noWindowResult = await BfvGameShutdown.CloseAsync(noWindow, gracefulTimeout, terminationTimeout);
        Check(noWindowResult.Outcome == BfvShutdownOutcome.Terminated && noWindowResult.Succeeded,
            "a process without a closeable window must use the termination fallback");
        Check(noWindow.CloseCalls == 1 && noWindow.TerminateCalls == 1 && noWindow.Waits.Count == 1,
            "the fallback must run directly when the window close request is unavailable");

        var terminateFailed = new FakeShutdownProcess
        {
            TerminateResult = false,
            TerminateError = "access denied"
        };
        terminateFailed.WaitResults.Enqueue(false);
        var terminateFailedResult =
            await BfvGameShutdown.CloseAsync(terminateFailed, gracefulTimeout, terminationTimeout);
        Check(terminateFailedResult.Outcome == BfvShutdownOutcome.Failed &&
              !terminateFailedResult.Succeeded &&
              terminateFailedResult.Error == "access denied",
            "a failed termination request must be reported as a failure");
        Check(terminateFailed.TerminateCalls == 1,
            "a failed termination request must not be reported as success");

        var neverExits = new FakeShutdownProcess();
        neverExits.WaitResults.Enqueue(false);
        neverExits.WaitResults.Enqueue(false);
        var neverExitsResult = await BfvGameShutdown.CloseAsync(neverExits, gracefulTimeout, terminationTimeout);
        Check(neverExitsResult.Outcome == BfvShutdownOutcome.Failed && !neverExitsResult.Succeeded &&
              !string.IsNullOrWhiteSpace(neverExitsResult.Error),
            "a BFV process that remains alive after termination must fail the close");

        var wrongProcess = new FakeShutdownProcess { ProcessName = "notepad" };
        var wrongResult = await BfvGameShutdown.CloseAsync(wrongProcess, gracefulTimeout, terminationTimeout);
        Check(wrongResult.Outcome == BfvShutdownOutcome.Failed && !wrongResult.Succeeded,
            "a process that is not BFV must never be closed");
        Check(wrongProcess.CloseCalls == 0 && wrongProcess.TerminateCalls == 0 && wrongProcess.Waits.Count == 0,
            "a non-BFV process must not receive close or termination requests");

        var preCanceled = new CancellationToken(true);
        var canceled = new FakeShutdownProcess();
        var wasCanceled = false;
        try
        {
            await BfvGameShutdown.CloseAsync(canceled, cancellationToken: preCanceled);
        }
        catch (OperationCanceledException)
        {
            wasCanceled = true;
        }

        Check(wasCanceled, "a pre-canceled shutdown must stop before touching the process");
        Check(canceled.CloseCalls == 0 && canceled.TerminateCalls == 0,
            "a canceled shutdown must not request close or termination");
    }

    private sealed class FakeShutdownProcess : IBfvShutdownProcess
    {
        public string ProcessName { get; set; } = BfvGameShutdown.ProcessName;

        public int Id { get; init; } = 4242;

        public bool HasExited { get; set; }

        public bool CloseResult { get; set; } = true;

        public bool TerminateResult { get; set; } = true;

        public string? TerminateError { get; set; }

        public Queue<bool> WaitResults { get; } = new();

        public List<TimeSpan> Waits { get; } = new();

        public int CloseCalls { get; private set; }

        public int TerminateCalls { get; private set; }

        public bool TryRequestClose()
        {
            CloseCalls++;
            return CloseResult;
        }

        public Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Waits.Add(timeout);
            var exited = WaitResults.Count > 0 && WaitResults.Dequeue();
            if (exited)
                HasExited = true;
            return Task.FromResult(exited);
        }

        public bool TryTerminate(out string? error)
        {
            TerminateCalls++;
            if (TerminateResult)
            {
                error = null;
                return true;
            }

            error = TerminateError ?? "termination denied";
            return false;
        }
    }
}
