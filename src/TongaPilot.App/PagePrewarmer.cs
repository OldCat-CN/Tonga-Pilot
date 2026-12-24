using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Warms hidden pages so the first navigation does not pay WinForms window
/// handle creation, the first layout pass and first paint-cache setup. Work is
/// done on the UI thread one small unit per timer tick, so a click that arrives
/// while warming only waits for the current unit.
/// </summary>
internal sealed class PagePrewarmer : IDisposable
{
    private const int TickIntervalMs = 25;
    private readonly LauncherTabControl _tabs;
    private readonly LauncherLog _log;
    private readonly Action<LauncherTabPage>? _warmPageVisuals;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Queue<LauncherTabPage> _pages = new();
    private readonly HashSet<LauncherTabPage> _queuedPages = new();
    private readonly HashSet<LauncherTabPage> _warmedPages = new();
    private readonly Queue<ThumbnailJob> _thumbnails = new();
    private bool _disposed;

    internal PagePrewarmer(LauncherTabControl tabs, LauncherLog log, Action<LauncherTabPage>? warmPageVisuals = null)
    {
        _tabs = tabs ?? throw new ArgumentNullException(nameof(tabs));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _warmPageVisuals = warmPageVisuals;
        _timer = new System.Windows.Forms.Timer { Interval = TickIntervalMs };
        _timer.Tick += (_, _) => ProcessNext();
    }

    internal void Start(IEnumerable<LauncherTabPage> pages, bool warmListThumbnails)
    {
        if (_disposed)
            return;

        Reset();
        foreach (var page in pages)
            EnqueuePage(page);
        if (warmListThumbnails)
            QueueListThumbnails();
        EnsureTimer();
    }

    /// <summary>
    /// Finishes a queued page immediately while it is still hidden. Navigation
    /// calls this before changing the selected page so remaining handle,
    /// layout and overlay-cache work cannot race the first visible frame.
    /// </summary>
    internal void WarmNow(LauncherTabPage page)
    {
        if (_disposed || page is null || page.IsDisposed || page.Visible || !_tabs.ContainsPage(page))
            return;

        _queuedPages.Remove(page);
        if (_warmedPages.Contains(page))
            return;

        try
        {
            if (WarmPage(page))
                _warmedPages.Add(page);
        }
        catch (Exception ex)
        {
            _log.Warn("Page warm-up before navigation failed: " + ex.Message);
        }
    }

    internal void Reset()
    {
        if (_disposed)
            return;
        _timer.Stop();
        _pages.Clear();
        _queuedPages.Clear();
        _warmedPages.Clear();
        _thumbnails.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        _pages.Clear();
        _queuedPages.Clear();
        _warmedPages.Clear();
        _thumbnails.Clear();
    }

    private void EnqueuePage(LauncherTabPage page)
    {
        if (page is null || page.IsDisposed || page.Visible || !_tabs.ContainsPage(page))
            return;
        if (_warmedPages.Contains(page) || !_queuedPages.Add(page))
            return;
        _pages.Enqueue(page);
    }

    private void QueueListThumbnails()
    {
        if (MapCatalog.KnownMaps.Length == 0)
            return;

        // ServerListPainter uses a DPI-scaled 45 logical pixel tile. The width
        // follows the same 16:9 calculation as its paint routine.
        var scale = Math.Max(1f, _tabs.DeviceDpi / 96f);
        var height = Math.Max(2, (int)Math.Round(ServerListPainter.ThumbnailHeightLogical * scale));
        var width = Math.Max(2, (int)Math.Round(height * 16.0 / 9.0));
        foreach (var map in MapCatalog.KnownMaps)
            _thumbnails.Enqueue(new ThumbnailJob(map, width, height));
    }

    private void EnsureTimer()
    {
        if (_disposed || _timer.Enabled)
            return;
        if (_pages.Count > 0 || _thumbnails.Count > 0)
            _timer.Start();
    }

    private void ProcessNext()
    {
        if (_disposed)
            return;

        while (_pages.Count > 0)
        {
            var page = _pages.Dequeue();
            if (!_queuedPages.Remove(page))
                continue;
            if (page.IsDisposed || !_tabs.ContainsPage(page) || page.Visible || _warmedPages.Contains(page))
                continue;

            try
            {
                if (WarmPage(page))
                    _warmedPages.Add(page);
            }
            catch (Exception ex)
            {
                _log.Warn("Page prewarm failed: " + ex.Message);
            }

            EnsureTimer();
            return;
        }

        if (_thumbnails.Count > 0)
        {
            var job = _thumbnails.Dequeue();
            try
            {
                MapThumbnailCache.GetTile(job.MapPath, job.Width, job.Height);
            }
            catch (Exception ex)
            {
                _log.Warn("Thumbnail prewarm failed: " + ex.Message);
            }

            EnsureTimer();
            return;
        }

        _timer.Stop();
    }

    private bool WarmPage(LauncherTabPage page)
    {
        var bounds = _tabs.DisplayRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        ControlPrewarm.Prepare(page, bounds);
        _warmPageVisuals?.Invoke(page);
        return true;
    }

    private readonly struct ThumbnailJob
    {
        internal ThumbnailJob(string mapPath, int width, int height)
        {
            MapPath = mapPath;
            Width = width;
            Height = height;
        }

        internal string MapPath { get; }
        internal int Width { get; }
        internal int Height { get; }
    }
}

/// <summary>
/// Hidden-control warm-up primitives. WinForms creates a control handle only
/// when the control is first shown, and a hidden page is not stretched/laid
/// out by its parent. Both can be done ahead of time without making the page
/// visible. Controls whose own visibility state is false (inactive rule
/// categories, inactive Bot groups) are intentionally left lazy.
/// </summary>
internal static class ControlPrewarm
{
    private const int StateVisible = 0x00000002;
    private static readonly (MethodInfo Method, object Value)? GetStateTarget = ResolveGetState();
    private static readonly object[]? VisibleStateArgs = GetStateTarget is { } target ? new[] { target.Value } : null;
    private static readonly MethodInfo? CreateHandleMethod = typeof(Control).GetMethod(
        "CreateHandle",
        BindingFlags.Instance | BindingFlags.NonPublic,
        null,
        Type.EmptyTypes,
        null);

    private static (MethodInfo Method, object Value)? ResolveGetState()
    {
        // .NET 8 uses a private Control.States enum parameter; older runtimes
        // used int. Locate the one-argument boolean GetState method and build
        // the matching enum value instead of hard-coding the parameter type.
        foreach (var method in typeof(Control).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (method.Name != "GetState" || method.ReturnType != typeof(bool))
                continue;
            var parameters = method.GetParameters();
            if (parameters.Length != 1)
                continue;
            var parameterType = parameters[0].ParameterType;
            try
            {
                var value = parameterType.IsEnum
                    ? Enum.ToObject(parameterType, StateVisible)
                    : Convert.ChangeType(StateVisible, parameterType);
                return (method, value);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    internal static void Prepare(Control page, Rectangle bounds)
    {
        if (page.IsDisposed)
            return;

        if (page.Bounds != bounds)
            page.Bounds = bounds;

        page.PerformLayout();
        LayoutVisibleChildren(page);

        if (CreateHandleMethod is not null)
        {
            TryCreateHandle(page);
            if (GetStateTarget is not null)
                CreateVisibleChildHandles(page);
        }

        if (GetStateTarget is not null)
            WarmVisualCaches(page);
    }

    private static void LayoutVisibleChildren(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child.IsDisposed || !IsOwnVisible(child))
                continue;
            if (!child.HasChildren)
                continue;

            child.PerformLayout();
            LayoutVisibleChildren(child);
        }
    }

    private static void CreateVisibleChildHandles(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child.IsDisposed || !IsOwnVisible(child))
                continue;

            TryCreateHandle(child);
            CreateVisibleChildHandles(child);
        }
    }

    private static void WarmVisualCaches(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child.IsDisposed || !IsOwnVisible(child))
                continue;

            if (child is LauncherCardPanel card)
                card.GetCardOverlayBitmap();
            else if (child is RotationPreviewControl preview)
                preview.PrewarmTiles();

            WarmVisualCaches(child);
        }
    }

    private static void TryCreateHandle(Control control)
    {
        if (control.IsHandleCreated || CreateHandleMethod is null)
            return;

        try
        {
            CreateHandleMethod.Invoke(control, null);
        }
        catch
        {
            // A failed warm-up only means the normal first-show path creates
            // that handle later.
        }
    }

    internal static bool IsOwnVisible(Control control)
    {
        if (GetStateTarget is not { } target || VisibleStateArgs is null)
            return false;

        try
        {
            return (bool)target.Method.Invoke(control, VisibleStateArgs)!;
        }
        catch
        {
            return false;
        }
    }
}
