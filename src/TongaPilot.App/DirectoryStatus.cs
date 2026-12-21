using System;

namespace TongaPilot;

/// <summary>
/// Shared, display-neutral snapshot of the online directory status. The online
/// page renders it; diagnostics may read it without depending on that page.
/// </summary>
internal sealed class DirectoryStatus
{
    private string _source = "目录: 未加载";
    private object?[] _args = Array.Empty<object?>();

    public int RoomCount { get; set; }

    public void Set(string source, params object?[] args)
    {
        _source = source ?? string.Empty;
        _args = args ?? Array.Empty<object?>();
    }

    public string Text => _args.Length == 0
        ? Loc.T(_source)
        : Loc.F(_source, _args);
}
