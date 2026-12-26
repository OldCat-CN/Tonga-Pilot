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

    public bool CanGoBack(bool allowSkip = true) => _history.Count > 0;

    public void Reset(string pageId)
    {
        _history.Clear();
        Current = pageId;
    }

    public void Navigate(string pageId, bool recordCurrent, bool clearOnArrival = false)
    {
        var current = Current;
        if (recordCurrent && current is not null)
            _history.Add(current);
        if (clearOnArrival)
            _history.Clear();
        Current = pageId;
    }

    public string? PeekBack()
    {
        return _history.Count > 0 ? _history[^1] : null;
    }

    public string? TakeBack()
    {
        if (_history.Count == 0)
            return null;
        var page = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Current = page;
        return page;
    }

    /// <summary>
    /// Drops the newest history entry without changing Current. Used when a
    /// previous page is no longer reachable, so the remaining stack can be
    /// inspected safely before committing a back navigation.
    /// </summary>
    public bool DiscardBack()
    {
        if (_history.Count == 0)
            return false;
        _history.RemoveAt(_history.Count - 1);
        return true;
    }

    public void ReplaceCurrent(string pageId) => Current = pageId;
}
