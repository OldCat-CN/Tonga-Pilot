using Microsoft.UI.Dispatching;
using TongaPilot.Application.Services;

namespace TongaPilot.Platform;

internal sealed class WinUiDispatcher : IUiDispatcher
{
    private readonly DispatcherQueue _queue;

    public WinUiDispatcher(DispatcherQueue queue) => _queue = queue;

    public bool HasThreadAccess => _queue.HasThreadAccess;

    public void Post(Action action)
    {
        if (!_queue.TryEnqueue(() =>
            {
                try { action(); }
                catch { /* UI callbacks must not take down the dispatcher pump. */ }
            }))
        {
            // The application is shutting down.
        }
    }

    public Task InvokeAsync(Action action)
    {
        if (_queue.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.TryEnqueue(() =>
            {
                try
                {
                    action();
                    completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }))
            completion.TrySetCanceled();
        return completion.Task;
    }
}
