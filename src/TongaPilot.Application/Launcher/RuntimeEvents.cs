namespace TongaPilot.Application.Launcher;

public enum RuntimeStatusSeverity
{
    Neutral,
    Info,
    Success,
    Warning,
    Error
}

public enum RuntimeLossKind
{
    None,
    GameExited,
    ControlDisconnected
}

public sealed class RuntimeAccessChangedEventArgs : EventArgs
{
    public RuntimeAccessChangedEventArgs(bool granted, RuntimeLossKind lossKind = RuntimeLossKind.None)
    {
        Granted = granted;
        LossKind = lossKind;
    }

    public bool Granted { get; }
    public RuntimeLossKind LossKind { get; }
}

public sealed class RuntimeStatusChangedEventArgs : EventArgs
{
    public RuntimeStatusChangedEventArgs(string? startStatusSource = null)
    {
        StartStatusSource = startStatusSource;
    }

    public string? StartStatusSource { get; }
}
