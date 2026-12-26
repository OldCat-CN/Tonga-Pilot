using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>Display-neutral snapshot of the online directory status.</summary>
public sealed class DirectoryStatus
{
    private readonly object _gate = new();
    private string _source = "目录: 未加载";
    private object?[] _args = Array.Empty<object?>();

    public int RoomCount { get; set; }

    public void Set(string source, params object?[] args)
    {
        lock (_gate)
        {
            _source = source ?? string.Empty;
            _args = args ?? Array.Empty<object?>();
        }
    }

    public string Text
    {
        get
        {
            lock (_gate)
            {
                return _args.Length == 0
                    ? LauncherLocalization.T(_source)
                    : LauncherLocalization.F(_source, _args);
            }
        }
    }
}
