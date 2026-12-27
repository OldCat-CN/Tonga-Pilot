using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public enum BfvShutdownOutcome
{
    AlreadyExited,
    ClosedGracefully,
    Terminated,
    Failed
}

public sealed record BfvShutdownResult(BfvShutdownOutcome Outcome, string? Error = null)
{
    public bool Succeeded => Outcome is
        BfvShutdownOutcome.AlreadyExited or
        BfvShutdownOutcome.ClosedGracefully or
        BfvShutdownOutcome.Terminated;
}

/// <summary>
/// Platform seam for closing the single BFV process tracked by the launcher.
/// Tests can supply a fake process without touching the real game.
/// </summary>
public interface IBfvShutdownProcess
{
    string ProcessName { get; }

    int Id { get; }

    bool HasExited { get; }

    bool TryRequestClose();

    Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken cancellationToken);

    bool TryTerminate(out string? error);
}

/// <summary>
/// Closes one launcher-tracked Battlefield V process after the user explicitly
/// confirms returning to the launch page or exiting the launcher. Only the
/// supplied process is eligible; this helper never enumerates or terminates
/// Steam, EA, EAAC, or unrelated processes. A normal window close is attempted
/// first, then the already confirmed BFV process is terminated if it has not
/// exited before the short grace period ends.
/// </summary>
public static class BfvGameShutdown
{
    public const string ProcessName = "bfv";
    public static readonly TimeSpan DefaultGracefulCloseTimeout = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan DefaultTerminationTimeout = TimeSpan.FromSeconds(5);

    public static IBfvShutdownProcess? TryCapture(Process process, out string? error)
    {
        ArgumentNullException.ThrowIfNull(process);
        error = null;
        try
        {
            process.Refresh();
            var name = process.ProcessName;
            if (!string.Equals(name, ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Tracked process '{name}' is not BFV.";
                return null;
            }

            return new WindowsBfvShutdownProcess(process, name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            error = "Could not access the tracked BFV process: " + ex.Message;
            return null;
        }
    }

    public static async Task<BfvShutdownResult> CloseAsync(
        IBfvShutdownProcess process,
        TimeSpan? gracefulCloseTimeout = null,
        TimeSpan? terminationTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(process);
        var gracefulTimeout = gracefulCloseTimeout ?? DefaultGracefulCloseTimeout;
        var terminationWait = terminationTimeout ?? DefaultTerminationTimeout;
        if (gracefulTimeout < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(gracefulCloseTimeout));
        if (terminationWait <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(terminationTimeout));

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(process.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return new BfvShutdownResult(BfvShutdownOutcome.Failed,
                    $"Refusing to close non-BFV process '{process.ProcessName}'.");
            }

            if (process.HasExited)
                return new BfvShutdownResult(BfvShutdownOutcome.AlreadyExited);

            if (process.TryRequestClose())
            {
                if (await process.WaitForExitAsync(gracefulTimeout, cancellationToken).ConfigureAwait(false))
                    return new BfvShutdownResult(BfvShutdownOutcome.ClosedGracefully);
                if (process.HasExited)
                    return new BfvShutdownResult(BfvShutdownOutcome.ClosedGracefully);
            }
            else if (process.HasExited)
            {
                return new BfvShutdownResult(BfvShutdownOutcome.AlreadyExited);
            }

            if (!process.TryTerminate(out var error))
                return new BfvShutdownResult(BfvShutdownOutcome.Failed,
                    error ?? "The BFV termination request failed.");

            if (await process.WaitForExitAsync(terminationWait, cancellationToken).ConfigureAwait(false))
                return new BfvShutdownResult(BfvShutdownOutcome.Terminated);
            if (process.HasExited)
                return new BfvShutdownResult(BfvShutdownOutcome.Terminated);

            return new BfvShutdownResult(BfvShutdownOutcome.Failed,
                "BFV did not exit after the termination request.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new BfvShutdownResult(BfvShutdownOutcome.Failed, ex.Message);
        }
    }

    private sealed class WindowsBfvShutdownProcess : IBfvShutdownProcess
    {
        private readonly Process _process;

        public WindowsBfvShutdownProcess(Process process, string processName)
        {
            _process = process;
            ProcessName = processName;
        }

        public string ProcessName { get; }

        public int Id => _process.Id;

        public bool HasExited
        {
            get
            {
                _process.Refresh();
                return _process.HasExited;
            }
        }

        public bool TryRequestClose()
        {
            try
            {
                return _process.CloseMainWindow();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return false;
            }
        }

        public async Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (HasExited)
                return true;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout > TimeSpan.Zero)
                timeoutCts.CancelAfter(timeout);
            else
                timeoutCts.Cancel();

            try
            {
                await _process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return HasExited;
            }
            catch (InvalidOperationException)
            {
                return HasExited;
            }
        }

        public bool TryTerminate(out string? error)
        {
            error = null;
            try
            {
                _process.Refresh();
                if (_process.HasExited)
                    return true;
                _process.Kill(entireProcessTree: false);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                try
                {
                    if (_process.HasExited)
                        return true;
                }
                catch
                {
                    // Report the original termination error below.
                }

                error = "Could not terminate BFV: " + ex.Message;
                return false;
            }
        }
    }
}
