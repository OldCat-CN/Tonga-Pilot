using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Owns the dedicated STA UI thread and message loop for the loading window.
/// The main window's UI thread can build the shell without blocking the loader.
/// </summary>
internal sealed class LauncherLoadingThread : IDisposable
{
    private readonly TaskCompletionSource<bool> _shown =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private volatile LauncherLoadingWindow? _window;
    private int _closeRequested;
    private int _disposed;

    public Task<bool> Shown => _shown.Task;

    public LauncherLoadingThread(IntPtr ownerHandle, Rectangle bounds, float uiScale)
    {
        _thread = new Thread(() => Run(ownerHandle, bounds, uiScale))
        {
            IsBackground = true,
            Name = "TongaPilot loading UI"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void Run(IntPtr ownerHandle, Rectangle bounds, float uiScale)
    {
        LauncherLoadingWindow? window = null;
        try
        {
            if (Volatile.Read(ref _closeRequested) != 0)
            {
                _shown.TrySetResult(false);
                return;
            }

            window = new LauncherLoadingWindow(ownerHandle, bounds, uiScale);
            _window = window;
            window.Shown += (_, _) =>
            {
                try { window.Update(); } catch { }
                _shown.TrySetResult(true);
                if (Volatile.Read(ref _closeRequested) != 0)
                    BeginClose(window);
            };
            Application.Run(window);
        }
        catch
        {
            _shown.TrySetResult(false);
        }
        finally
        {
            _window = null;
            try { window?.Dispose(); } catch { }
            _shown.TrySetResult(false);
        }
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closeRequested, 1) != 0)
            return;

        var window = _window;
        if (window is null)
            return;

        try
        {
            BeginClose(window);
        }
        catch
        {
            // The loader thread may already have ended.
        }
    }

    private static void BeginClose(LauncherLoadingWindow window)
    {
        try
        {
            window.BeginInvoke(new Action(window.Close));
        }
        catch
        {
            // The loader thread may already have ended.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Close();
    }
}
