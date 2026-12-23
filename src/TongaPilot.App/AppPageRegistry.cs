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
    private AppPage? _active;
    private bool _disposed;

    public IReadOnlyList<AppPage> Pages => _pages;

    public IEnumerable<AppPage> FeaturePages => _pages.Where(page => page.IsFeaturePage);

    public void Add(AppPage page)
    {
        if (page is null)
            throw new ArgumentNullException(nameof(page));
        if (_byId.ContainsKey(page.Id))
            throw new InvalidOperationException($"Duplicate page id: {page.Id}");

        _pages.Add(page);
        _byId.Add(page.Id, page);
        _byView.Add(page.View, page);
    }

    public AppPage? Find(string pageId) =>
        _byId.TryGetValue(pageId, out var page) ? page : null;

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

    public void NotifyDpiChanged()
    {
        foreach (var page in _pages)
            page.OnDpiChanged();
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
        foreach (var page in _pages)
        {
            try { page.Dispose(); } catch { }
        }
    }
}
