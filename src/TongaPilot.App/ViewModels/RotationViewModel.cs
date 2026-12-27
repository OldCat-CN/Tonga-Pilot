using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class RotationQueueItemViewModel : ObservableObject
{
    private ImageSource? _thumbnail;

    public RotationQueueItemViewModel(MapRotationEntry entry, int index, Action<int> remove)
    {
        Entry = entry;
        Index = index;
        RemoveCommand = new RelayCommand(() => remove(Index));
    }

    public MapRotationEntry Entry { get; }
    public int Index { get; }
    public RelayCommand RemoveCommand { get; }
    public string Header => $"{Index + 1:00} · {MapCatalog.DisplayName(Entry.Level)}";
    public string Details => $"{MapCatalog.ModeDisplayName(Entry.Mode)} · {Entry.NormalizedRounds} 回合";
    public ImageSource? Thumbnail { get => _thumbnail; set => SetProperty(ref _thumbnail, value); }
}

public sealed class RotationViewModel : LocalizedViewModelBase
{
    private double _rounds = 1;
    private IReadOnlyList<RotationQueueItemViewModel> _queueItems = Array.Empty<RotationQueueItemViewModel>();
    private string _currentMapText = string.Empty;
    private string _currentRoundText = string.Empty;
    private ImageSource? _currentMapThumbnail;
    private string _statusSource = "尚未加入游戏模式和地图队列。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private CancellationTokenSource? _thumbnailCts;

    public RotationViewModel(LauncherContext context)
        : base(context, PageIds.Rotation, "游戏模式和地图")
    {
        Selector = new HostSettingsViewModel(context);
        var activeHost = context.RoomSession.Current?.HostSettings ?? context.LanSession.Current?.Settings;
        var initial = activeHost ?? context.RoomProfile.ToHostSettings(context.ServerSettingsProfile);
        Selector.SelectModeAndMap(initial.Mode, initial.Level);
        if (activeHost is not null)
            Context.MapRotation.SyncCurrent(activeHost);
        JoinQueueCommand = new AsyncRelayCommand(JoinQueueAsync, () => !_busy, HandleError);
        ClearQueueCommand = new RelayCommand(ClearQueue);
        Context.MapRotation.Changed += OnRotationChanged;
        RefreshQueue();
    }

    public HostSettingsViewModel Selector { get; }
    public AsyncRelayCommand JoinQueueCommand { get; }
    public RelayCommand ClearQueueCommand { get; }
    public string Subtitle => T("选择地图与模式加入轮换队列。当前地图和回合显示在队列上方，开始下一回合会按队列顺序推进。");
    public string ModeLabel => T("游戏模式");
    public string MapLabel => T("地图");
    public string RoundsLabel => T("回合数");
    public string JoinQueueLabel => T("加入队列");
    public string ClearQueueLabel => T("清空队列");
    public string QueueTitle => T("地图队列");
    public string CurrentMapLabel => T("当前地图");
    public string CurrentRoundLabel => T("当前回合");
    public string QueueEmptyText => T("队列为空。当前地图结束后将重复当前地图和回合周期。");
    public string CurrentMapText { get => _currentMapText; private set => SetProperty(ref _currentMapText, value); }
    public string CurrentRoundText { get => _currentRoundText; private set => SetProperty(ref _currentRoundText, value); }
    public ImageSource? CurrentMapThumbnail { get => _currentMapThumbnail; private set => SetProperty(ref _currentMapThumbnail, value); }
    public IReadOnlyList<RotationQueueItemViewModel> QueueItems { get => _queueItems; private set => SetProperty(ref _queueItems, value); }
    public bool HasQueueItems => _queueItems.Count > 0;
    public double Rounds
    {
        get => _rounds;
        set => SetProperty(ref _rounds, double.IsNaN(value) ? 1 : Math.Clamp(Math.Round(value), 1, 50));
    }
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool IsBusy => _busy;

    public override void OnActivated()
    {
        base.OnActivated();
        RefreshQueue();
    }

    public override void OnDeactivated() => base.OnDeactivated();

    private async Task JoinQueueAsync()
    {
        if (_busy)
            return;
        var map = Selector.Level;
        var mode = Selector.Mode;
        if (string.IsNullOrWhiteSpace(map) || string.IsNullOrWhiteSpace(mode))
        {
            await Context.Dialogs.ShowMessageAsync(T("游戏模式和地图"), T("请先选择地图和游戏模式。"), UserMessageKind.Warning)
                .ConfigureAwait(true);
            return;
        }
        if (!BattlefieldModeCatalog.IsCompatible(map, mode))
        {
            await Context.Dialogs.ShowMessageAsync(T("游戏模式和地图"), T("所选地图不支持当前游戏模式。"), UserMessageKind.Warning)
                .ConfigureAwait(true);
            return;
        }

        Context.MapRotation.Enqueue(new MapRotationEntry(map, mode, (int)Math.Round(Rounds)));
        RefreshQueue();
        SetStatus("已加入队列: {0}", RuntimeStatusSeverity.Success, MapCatalog.DisplayName(map));
        _busy = true;
        JoinQueueCommand.RaiseCanExecuteChanged();
        try
        {
            await SendQueueToRuntimeAsync().ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            JoinQueueCommand.RaiseCanExecuteChanged();
        }
    }

    private void ClearQueue()
    {
        Context.MapRotation.ClearQueue();
        RefreshQueue();
        SetStatus("已清空地图队列。", RuntimeStatusSeverity.Neutral);
    }

    private async Task SendQueueToRuntimeAsync()
    {
        if (!Context.IsRconAuthenticated || Context.MapRotation.Queue.Count == 0)
            return;
        try
        {
            var text = string.Join("\n", Context.MapRotation.Queue.Select(item => item.ToCommandLine())) + "\n";
            await Context.Runtime.SendRconAsync(RconCommands.MapRotation(text), Context.Lifetime).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not send the map rotation queue: " + ex.Message);
            SetStatus("队列已更新，但运行中的服务器未接受轮换命令。", RuntimeStatusSeverity.Warning);
        }
    }

    private void OnRotationChanged(object? sender, EventArgs args)
    {
        Context.Dispatcher.Post(RefreshQueue);
    }

    private void RefreshQueue()
    {
        var snapshot = Context.MapRotation.Snapshot;
        if (snapshot is null)
        {
            CurrentMapText = T("尚未开始房间");
            CurrentRoundText = T("尚未开始回合");
            CurrentMapThumbnail = null;
            var queuedItems = Context.MapRotation.Queue
                .Select((entry, index) => new RotationQueueItemViewModel(entry, index, RemoveQueueItem))
                .ToList();
            QueueItems = queuedItems;
            OnPropertyChanged(nameof(HasQueueItems));
            LoadThumbnailsAsync(null, queuedItems);
            return;
        }

        CurrentMapText = MapCatalog.DisplayName(snapshot.Current.Level);
        CurrentRoundText = F("第 {0} / {1} 回合 · 换边第 {2} / 2 局",
            snapshot.CurrentRound, snapshot.Current.NormalizedRounds, snapshot.CurrentMatch);
        var items = snapshot.Queue
            .Select((entry, index) => new RotationQueueItemViewModel(entry, index, RemoveQueueItem))
            .ToList();
        QueueItems = items;
        OnPropertyChanged(nameof(HasQueueItems));
        LoadThumbnailsAsync(snapshot.Current.Level, items);
    }

    private void RemoveQueueItem(int index)
    {
        if (Context.MapRotation.RemoveAt(index))
        {
            RefreshQueue();
            SetStatus("已从队列移除地图。", RuntimeStatusSeverity.Neutral);
        }
    }

    private async void LoadThumbnailsAsync(string? currentLevel, IReadOnlyList<RotationQueueItemViewModel> items)
    {
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _thumbnailCts.Token;
        try
        {
            if (!string.IsNullOrWhiteSpace(currentLevel))
                CurrentMapThumbnail = await MapImageCache.GetAsync(currentLevel, 220).ConfigureAwait(true);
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

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    protected override void RefreshLocalization()
    {
        Selector.RefreshLocalization();
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(ModeLabel));
        OnPropertyChanged(nameof(MapLabel));
        OnPropertyChanged(nameof(RoundsLabel));
        OnPropertyChanged(nameof(JoinQueueLabel));
        OnPropertyChanged(nameof(ClearQueueLabel));
        OnPropertyChanged(nameof(QueueTitle));
        OnPropertyChanged(nameof(CurrentMapLabel));
        OnPropertyChanged(nameof(CurrentRoundLabel));
        OnPropertyChanged(nameof(QueueEmptyText));
        OnPropertyChanged(nameof(StatusText));
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Rotation command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync(T("游戏模式和地图"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.MapRotation.Changed -= OnRotationChanged;
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        base.Dispose();
    }
}
