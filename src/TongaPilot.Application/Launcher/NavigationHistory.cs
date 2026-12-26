namespace TongaPilot.Application.Launcher;

/// <summary>
/// Pure navigation history. Callers confirm a pending navigation before
/// mutating it, so a cancelled confirmation can never change history.
/// </summary>
public sealed class NavigationHistory
{
    private readonly List<string> _history = new();

    public string? Current { get; private set; }

    public IReadOnlyList<string> Entries => _history;

    public bool CanGoBack(bool allowSkip = true) =>
        allowSkip ? _history.Count > 0 : _history.Count > 0 && IsRecordable(_history[^1]);

    public void Reset(string pageId)
    {
        _history.Clear();
        Current = pageId;
    }

    public void Navigate(string pageId, bool recordCurrent, bool clearOnArrival = false)
    {
        if (recordCurrent && Current is not null && IsRecordable(Current))
            _history.Add(Current);
        if (clearOnArrival)
            _history.Clear();
        Current = pageId;
    }

    public string? PeekBack()
    {
        for (var i = _history.Count - 1; i >= 0; i--)
        {
            if (IsRecordable(_history[i]))
                return _history[i];
        }
        return null;
    }

    public string? TakeBack()
    {
        while (_history.Count > 0)
        {
            var page = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (IsRecordable(page))
            {
                Current = page;
                return page;
            }
        }
        return null;
    }

    public void ReplaceCurrent(string pageId) => Current = pageId;

    private static bool IsRecordable(string pageId) =>
        pageId is not (PageIds.Start or PageIds.MainMenu);
}
