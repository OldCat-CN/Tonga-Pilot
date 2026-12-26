using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Owns the feature page list and page lifecycle. Shell code never enumerates
/// concrete page types to build, unlock, localize or persist them.
/// </summary>
internal sealed class AppPageRegistry : IDisposable
{
    private readonly List<AppPage> _pages = new();
    private readonly Dictionary<string, AppPage> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<LauncherTabPage, AppPage> _byView = new();
    private readonly Dictionary<AppPage, int> _appliedDpis = new();
    private readonly Queue<Func<AppPage>> _deferred = new();
    private AppPage? _active;
    private bool _disposed;

    public IReadOnlyList<AppPage> Pages => _pages;

    public IEnumerable<AppPage> FeaturePages => _pages.Where(page => page.IsFeaturePage);

    /// <summary>True while RCON-gated pages are still waiting to be built.</summary>
    public bool HasDeferredPages => _deferred.Count > 0;

    /// <summary>
    /// Registers a page factory for later construction. Deferred pages are
    /// built in registration order by the shell after the start click, so
    /// startup only pays for the visible shell and utility pages.
    /// </summary>
    public void AddDeferred(Func<AppPage> factory)
    {
        if (factory is null)
            throw new ArgumentNullException(nameof(factory));
        _deferred.Enqueue(factory);
    }

    /// <summary>Builds one deferred page and registers it; null when none remain.</summary>
    public AppPage? AddNextDeferred()
    {
        if (_deferred.Count == 0)
            return null;
        var page = _deferred.Dequeue()();
        Add(page);
        return page;
    }

    public void Add(AppPage page)
    {
        if (page is null)
            throw new ArgumentNullException(nameof(page));
        if (_byId.ContainsKey(page.Id))
            throw new InvalidOperationException($"Duplicate page id: {page.Id}");

        _pages.Add(page);
        _byId.Add(page.Id, page);
        _byView.Add(page.View, page);
        // Pages are constructed at the current monitor DPI. Record that
        // baseline; when a hidden page is first shown after a monitor move,
        // the recorded DPI is stale and its page-specific layout is refreshed
        // lazily instead of during the WM_DPICHANGED handler.
        _appliedDpis[page] = UiFonts.ActiveDpi;
    }

    public AppPage? Find(string pageId) =>
        _byId.TryGetValue(pageId, out var page) ? page : null;

    public AppPage? FindByView(Control? view) =>
        view is LauncherTabPage tabPage && _byView.TryGetValue(tabPage, out var page)
            ? page
            : null;

    public T? Find<T>() where T : class => _pages.OfType<T>().FirstOrDefault();

    public void PrewarmView(Control? view)
    {
        if (view is LauncherTabPage tabPage && _byView.TryGetValue(tabPage, out var page))
            page.PrewarmVisuals();
    }

    public void NotifySelectedView(Control? view)
    {
        AppPage? next = null;
        if (view is LauncherTabPage tabPage)
            _byView.TryGetValue(tabPage, out next);

        if (ReferenceEquals(_active, next))
            return;

        _active?.OnDeactivated();
        _active = next;
        _active?.OnActivated();
    }

    public void NotifyFeatureAccessChanged(bool granted)
    {
        foreach (var page in _pages)
            page.OnFeatureAccessChanged(granted);
    }

    /// <summary>
    /// Applies a page's DPI-dependent layout only when that page is actually
    /// visible. Hidden pages keep their old record and are refreshed by
    /// <see cref="RefreshDpiIfNeeded"/> when they are selected.
    /// </summary>
    public void RefreshDpiIfNeeded(Control? view, int dpi)
    {
        if (view is LauncherTabPage tabPage &&
            _byView.TryGetValue(tabPage, out var page))
        {
            if (_appliedDpis.TryGetValue(page, out var applied) && applied == dpi)
                return;
            _appliedDpis[page] = dpi;
            page.OnDpiChanged();
        }
    }

    public void BindFromSettings()
    {
        foreach (var page in _pages)
            page.BindFromSettings();
    }

    public void SaveToSettings()
    {
        foreach (var page in _pages)
            page.SaveToSettings();
    }

    public bool ConfirmClose()
    {
        foreach (var page in _pages)
        {
            if (!page.ConfirmClose())
                return false;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _active?.OnDeactivated();
        _active = null;
        _deferred.Clear();
        _appliedDpis.Clear();
        foreach (var page in _pages)
        {
            try { page.Dispose(); } catch { }
        }
    }
}
