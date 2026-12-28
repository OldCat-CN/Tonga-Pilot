using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class RotationPreviewItemViewModel : ObservableObject
{
    private ImageSource? _thumbnail;

    public RotationPreviewItemViewModel(MapRotationEntry entry, bool isCurrent, bool isPending, int index)
    {
        Entry = entry;
        IsCurrent = isCurrent;
        IsPending = isPending;
        Index = index;
    }

    public MapRotationEntry Entry { get; }
    public bool IsCurrent { get; }
    public bool IsPending { get; }
    public int Index { get; }
    public string MapName => MapCatalog.DisplayName(Entry.Level);
    public string Details => LauncherLocalization.F("{0} · {1} 回合",
        MapCatalog.ModeDisplayName(Entry.Mode), Entry.NormalizedRounds);
    public string TagText => IsCurrent
        ? LauncherLocalization.T(IsPending ? "待应用" : "当前")
        : $"{Index + 1:00}";

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(MapName));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(TagText));
    }
}

/// <summary>
/// Compact host-room preview of the mandatory primary map and the optional
/// follow-up rotation. Thumbnails reuse the rotation page's map image cache.
/// </summary>
public sealed class RoomRotationQueueViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private IReadOnlyList<RotationPreviewItemViewModel> _items = Array.Empty<RotationPreviewItemViewModel>();
    private int _queueCount;
    private CancellationTokenSource? _thumbnailCts;
    private bool _disposed;

    public RoomRotationQueueViewModel(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _context.MapRotation.Changed += OnRotationChanged;
        _context.RoomSession.Changed += OnSessionChanged;
        _context.LanSession.Changed += OnSessionChanged;
        Refresh();
    }

    public string Title => LauncherLocalization.T("地图轮换");
    public string CountText => HasQueueItems
        ? LauncherLocalization.F("待轮换 {0} 张 · 循环", _queueCount)
        : LauncherLocalization.F("待轮换 {0} 张", _queueCount);
    public string EmptyText => LauncherLocalization.T("后续轮换为空，将重复当前地图。");
    public bool HasQueueItems => _queueCount > 0;
    public bool HasNoQueueItems => !HasQueueItems;
    public IReadOnlyList<RotationPreviewItemViewModel> Items
    {
        get => _items;
        private set => SetProperty(ref _items, value);
    }

    public void RefreshLocalization()
    {
        foreach (var item in _items)
            item.RefreshLocalization();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void Refresh()
    {
        if (_disposed)
            return;
        var snapshot = _context.MapRotation.Snapshot;
        var activeHost = _context.LanSession.Current?.Settings ?? _context.RoomSession.Current?.HostSettings;
        var pending = activeHost is not null && !SameMap(snapshot.Current, activeHost);
        var items = new List<RotationPreviewItemViewModel>
        {
            new(snapshot.Current, isCurrent: true, isPending: pending, index: 0)
        };
        for (var index = 0; index < snapshot.Queue.Count; index++)
            items.Add(new RotationPreviewItemViewModel(snapshot.Queue[index], isCurrent: false, isPending: false, index));

        _queueCount = snapshot.Queue.Count;
        Items = items;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasQueueItems));
        OnPropertyChanged(nameof(HasNoQueueItems));
        LoadThumbnailsAsync(items);
    }

    private async void LoadThumbnailsAsync(IReadOnlyList<RotationPreviewItemViewModel> items)
    {
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var token = _thumbnailCts.Token;
        try
        {
            foreach (var item in items)
            {
                if (token.IsCancellationRequested)
                    return;
                item.Thumbnail = await MapImageCache.GetAsync(item.Entry.Level, 160).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private static bool SameMap(MapRotationEntry entry, HostSettings host) =>
        string.Equals(entry.Level, host.Level, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(entry.Mode, host.Mode, StringComparison.OrdinalIgnoreCase);

    private void OnRotationChanged(object? sender, EventArgs args) =>
        _context.Dispatcher.Post(Refresh);

    private void OnSessionChanged(object? sender, EventArgs args) =>
        _context.Dispatcher.Post(Refresh);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _context.MapRotation.Changed -= OnRotationChanged;
        _context.RoomSession.Changed -= OnSessionChanged;
        _context.LanSession.Changed -= OnSessionChanged;
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
        GC.SuppressFinalize(this);
    }
}
