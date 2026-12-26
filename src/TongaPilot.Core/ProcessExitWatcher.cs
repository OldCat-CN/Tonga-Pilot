using System;
using System.Diagnostics;

namespace TongaPilot.Core;

/// <summary>
/// Watches one process for termination through its wait handle and exposes a
/// cheap synchronous fallback check. The exit callback is raised at most once
/// per tracked process, and callbacks from a previously tracked process are
/// ignored after <see cref="Watch"/> or <see cref="Clear"/> changes the target.
/// </summary>
public sealed class ProcessExitWatcher : IDisposable
{
    private readonly object _gate = new();
    private Process? _process;
    private EventHandler? _exitedHandler;
    private long _version;
    private long _exitRaisedVersion = -1;
    private int _watchedPid;
    private bool _eventsArmed;

    public event Action<int>? Exited;

    public int? WatchedPid
    {
        get
        {
            lock (_gate)
                return _process is null ? null : _watchedPid;
        }
    }

    /// <summary>
    /// Starts watching <paramref name="process"/>, or clears the watcher when
    /// <paramref name="process"/> is null. Returns true when process-exit
    /// notifications could be armed; when false, <see cref="PollForExit"/>
    /// can still detect the exit.
    /// </summary>
    public bool Watch(Process? process)
    {
        if (process is null)
        {
            Clear();
            return false;
        }

        lock (_gate)
        {
            if (ReferenceEquals(_process, process))
            {
                if (_eventsArmed)
                    return true;

                process.EnableRaisingEvents = true;
                _eventsArmed = true;
                return true;
            }

            Detach(_process, _exitedHandler);

            var version = ++_version;
            var pid = process.Id;
            EventHandler handler = (_, _) => RaiseExit(version, pid);
            _process = process;
            _watchedPid = pid;
            _exitedHandler = handler;
            _eventsArmed = false;

            process.Exited += handler;
            process.EnableRaisingEvents = true;
            _eventsArmed = true;
            return true;
        }
    }

    /// <summary>
    /// Synchronously checks the currently watched process without enumerating
    /// processes. Returns true when that process has exited (including when
    /// its handle is no longer readable), and raises <see cref="Exited"/> once
    /// if the wait-handle notification has not already done so.
    /// </summary>
    public bool PollForExit()
    {
        Process? process;
        long version;
        int pid;
        lock (_gate)
        {
            process = _process;
            if (process is null)
                return false;
            version = _version;
            pid = _watchedPid;
        }

        bool exited;
        try
        {
            exited = process.HasExited;
        }
        catch
        {
            exited = true;
        }

        if (!exited)
            return false;

        RaiseExit(version, pid);
        return true;
    }

    /// <summary>
    /// Stops watching the current process without consuming an exit that has
    /// already been raised for it.
    /// </summary>
    public void Clear()
    {
        Process? process;
        EventHandler? handler;
        lock (_gate)
        {
            process = _process;
            handler = _exitedHandler;
            _process = null;
            _exitedHandler = null;
            _watchedPid = 0;
            _eventsArmed = false;
            _version++;
        }

        Detach(process, handler);
    }

    public void Dispose() => Clear();

    private void RaiseExit(long version, int pid)
    {
        Action<int>? handler;
        lock (_gate)
        {
            if (version != _version || _exitRaisedVersion == version)
                return;

            _exitRaisedVersion = version;
            handler = Exited;
        }

        if (handler is null)
            return;

        try
        {
            handler(pid);
        }
        catch
        {
            // Consumer callbacks often marshal to another thread. An exception
            // escaping here would terminate a waiting thread-pool callback.
        }
    }

    private static void Detach(Process? process, EventHandler? handler)
    {
        if (process is null)
            return;

        if (handler is not null)
        {
            try { process.Exited -= handler; } catch { }
        }
        try { process.EnableRaisingEvents = false; } catch { }
    }
}
