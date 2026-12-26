namespace TongaPilot.Application.Services;

public interface IUiDispatcher
{
    bool HasThreadAccess { get; }
    void Post(Action action);
    Task InvokeAsync(Action action);
}

/// <summary>Dispatcher used by offline tests that do not have a UI thread.</summary>
public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public bool HasThreadAccess => true;
    public void Post(Action action) => action();
    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}
