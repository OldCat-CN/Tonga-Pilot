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
    public string Details => LauncherLocalization.F("{0} · {1} 回合",
        MapCatalog.ModeDisplayName(Entry.Mode), Entry.NormalizedRounds);
    public ImageSource? Thumbnail { get => _thumbnail; set => SetProperty(ref _thumbnail, value); }
}

public sealed class RotationEmptyQueueSlotViewModel
{
    public RotationEmptyQueueSlotViewModel(int slot, bool isNext)
    {
        SlotNumber = slot.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        Text = LauncherLocalization.T(isNext ? "下一个空位" : "空位 · 可继续添加轮换地图");
        IsNext = isNext;
    }

    public string SlotNumber { get; }
    public string Text { get; }
    public bool IsNext { get; }
}

public sealed class RotationPathNodeViewModel
{
    public RotationPathNodeViewModel(MapRotationEntry entry, bool isCurrent, bool showArrow, int queueIndex)
    {
        Entry = entry;
        IsCurrent = isCurrent;
        ShowArrow = showArrow;
        Label = isCurrent ? "NOW" : $"QUEUE {queueIndex:00}";
        MapName = MapCatalog.DisplayName(entry.Level);
    }

    public MapRotationEntry Entry { get; }
    public bool IsCurrent { get; }
    public bool ShowArrow { get; }
    public string Label { get; }
    public string MapName { get; }
}

public sealed class RotationViewModel : LocalizedViewModelBase
{
    public const int VisibleQueueSlots = 6;
    private const int VisiblePathQueueNodes = 2;
    private double _rounds = 1;
    private IReadOnlyList<RotationQueueItemViewModel> _queueItems = Array.Empty<RotationQueueItemViewModel>();
    private IReadOnlyList<RotationEmptyQueueSlotViewModel> _emptyQueueSlots = Array.Empty<RotationEmptyQueueSlotViewModel>();
    private IReadOnlyList<RotationPathNodeViewModel> _pathNodes = Array.Empty<RotationPathNodeViewModel>();
    private string _primaryLabel = string.Empty;
    private string _primaryMapText = string.Empty;
    private string _primaryRoundText = string.Empty;
    private string _primaryBadgeText = string.Empty;
    private string _primaryHint = string.Empty;
    private RuntimeStatusSeverity _primaryBadgeSeverity = RuntimeStatusSeverity.Neutral;
    private ImageSource? _primaryMapThumbnail;
    private string _statusSource = "主地图已自动载入。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private bool _isEditingPrimary;
    private CancellationTokenSource? _thumbnailCts;

    public RotationViewModel(LauncherContext context)
        : base(context, PageIds.Rotation, "游戏模式和地图")
    {
        Selector = new HostSettingsViewModel(context);
        var primary = Context.MapRotation.Snapshot.Current;
        Selector.SelectModeAndMap(primary.Mode, primary.Level);
        Rounds = primary.NormalizedRounds;
        EditPrimaryCommand = new RelayCommand(BeginEditPrimary, () => !IsEditingPrimary);
        SavePrimaryCommand = new AsyncRelayCommand(SavePrimaryAsync, () => IsEditingPrimary, HandleError);
        CancelEditCommand = new RelayCommand(CancelEditPrimary, () => IsEditingPrimary);
        JoinQueueCommand = new AsyncRelayCommand(JoinQueueAsync, () => !_busy && !IsEditingPrimary, HandleError);
        ClearQueueCommand = new RelayCommand(ClearQueue, () => !IsEditingPrimary);
        Context.MapRotation.Changed += OnRotationChanged;
        Context.RoomSession.Changed += OnHostSessionChanged;
        Context.LanSession.Changed += OnHostSessionChanged;
        RefreshRotationView();
    }

    public HostSettingsViewModel Selector { get; }
    public RelayCommand EditPrimaryCommand { get; }
    public AsyncRelayCommand SavePrimaryCommand { get; }
    public RelayCommand CancelEditCommand { get; }
    public AsyncRelayCommand JoinQueueCommand { get; }
    public RelayCommand ClearQueueCommand { get; }
    public string Subtitle => T("主地图始终保留且可编辑；后续轮换可以留空，开始下一回合会按顺序推进。");
    public string RotationTitle => T("轮换设置");
    public string AddQueueTitle => T("添加后续轮换项");
    public string ModeLabel => T("游戏模式");
    public string MapLabel => T("地图");
    public string RoundsLabel => T("回合数");
    public string JoinQueueLabel => T("加入后续轮换");
    public string ClearQueueLabel => T("清空后续队列");
    public string EditPrimaryLabel => T("修改");
    public string SavePrimaryLabel => T("保存修改");
    public string CancelEditLabel => T("取消");
    public string QueueTitle => T("后续轮换（可选）");
    public string QueueSummaryText => _queueItems.Count == 0
        ? T("队列为空 · 当前地图将循环")
        : _queueItems.Count > VisibleQueueSlots
            ? F("已排 {0} 张 · 向下滚动查看全部", _queueItems.Count)
            : F("已排 {0} 张 · 可继续添加", _queueItems.Count);
    public string PathTitle => T("轮换路径");
    public string PathLoopHint => T("队列耗尽 / 为空时回环到当前地图");
    public string PathCurrentCycleLabel => T("当前周期");
    public string PathQueueLabel => T("后续队列");
    public string PathTailLabel => T("队尾行为");
    public string PathTailValue => T("重复当前地图");
    public string PathCurrentCycleValue => F("{0} · {1} 回合",
        MapCatalog.ModeDisplayName(Context.MapRotation.Snapshot.Current.Mode),
        Context.MapRotation.Snapshot.Current.NormalizedRounds);
    public string PathQueueValue => F("{0} 张地图", _queueItems.Count);
    public string PathOverflowText => _queueItems.Count > VisiblePathQueueNodes
        ? F("另有 {0} 项", _queueItems.Count - VisiblePathQueueNodes)
        : string.Empty;
    public bool HasPathOverflow => _queueItems.Count > VisiblePathQueueNodes;
    public string PrimaryLabel { get => _primaryLabel; private set => SetProperty(ref _primaryLabel, value); }
    public string PrimaryMapText { get => _primaryMapText; private set => SetProperty(ref _primaryMapText, value); }
    public string PrimaryRoundText { get => _primaryRoundText; private set => SetProperty(ref _primaryRoundText, value); }
    public string PrimaryBadgeText { get => _primaryBadgeText; private set => SetProperty(ref _primaryBadgeText, value); }
    public string PrimaryHint { get => _primaryHint; private set => SetProperty(ref _primaryHint, value); }
    public RuntimeStatusSeverity PrimaryBadgeSeverity { get => _primaryBadgeSeverity; private set => SetProperty(ref _primaryBadgeSeverity, value); }
    public ImageSource? PrimaryMapThumbnail { get => _primaryMapThumbnail; private set => SetProperty(ref _primaryMapThumbnail, value); }
    public IReadOnlyList<RotationQueueItemViewModel> QueueItems { get => _queueItems; private set => SetProperty(ref _queueItems, value); }
    public IReadOnlyList<RotationEmptyQueueSlotViewModel> EmptyQueueSlots { get => _emptyQueueSlots; private set => SetProperty(ref _emptyQueueSlots, value); }
    public IReadOnlyList<RotationPathNodeViewModel> PathNodes { get => _pathNodes; private set => SetProperty(ref _pathNodes, value); }
    public bool HasQueueItems => _queueItems.Count > 0;
    public bool HasActiveRoom => Context.RoomSession.Current is not null || Context.LanSession.Current is not null;
    public string EditingTitle => HasActiveRoom ? T("正在编辑：当前地图") : T("正在编辑：开局地图");
    public bool IsEditingPrimary
    {
        get => _isEditingPrimary;
        private set
        {
            if (SetProperty(ref _isEditingPrimary, value))
            {
                OnPropertyChanged(nameof(EditingTitle));
                RaiseInteractiveState();
            }
        }
    }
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
        RefreshRotationView();
    }

    public override void OnDeactivated() => base.OnDeactivated();

    private void BeginEditPrimary()
    {
        if (IsEditingPrimary)
            return;
        ReloadSelectorFromPrimary();
        IsEditingPrimary = true;
        RefreshRotationView();
        SetStatus("正在编辑主地图；保存后才会替换轮换草稿。", RuntimeStatusSeverity.Neutral);
    }

    private async Task SavePrimaryAsync()
    {
        if (!IsEditingPrimary)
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

        var wasActiveRoom = HasActiveRoom;
        Context.MapRotation.UpdateCurrent(new MapRotationEntry(map, mode, (int)Math.Round(Rounds)));
        IsEditingPrimary = false;
        RefreshRotationView();
        SetStatus(wasActiveRoom
                ? "已更新当前地图；将在下一次“开始下一回合”时生效。"
                : "已更新开局地图；下一次创建对战时使用。",
            RuntimeStatusSeverity.Success);
    }

    private void CancelEditPrimary()
    {
        if (!IsEditingPrimary)
            return;
        IsEditingPrimary = false;
        ReloadSelectorFromPrimary();
        RefreshRotationView();
        SetStatus("已取消编辑主地图。", RuntimeStatusSeverity.Neutral);
    }

    private async Task JoinQueueAsync()
    {
        if (_busy || IsEditingPrimary)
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
        RefreshRotationView();
        SetStatus("已加入后续轮换: {0}", RuntimeStatusSeverity.Success, MapCatalog.DisplayName(map));
        _busy = true;
        RaiseInteractiveState();
        try
        {
            await SendQueueToRuntimeAsync().ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            RaiseInteractiveState();
        }
    }

    private void ClearQueue()
    {
        if (IsEditingPrimary)
            return;
        Context.MapRotation.ClearQueue();
        RefreshRotationView();
        SetStatus("已清空后续轮换。", RuntimeStatusSeverity.Neutral);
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
        Context.Dispatcher.Post(RefreshRotationView);
    }

    private void OnHostSessionChanged(object? sender, EventArgs args)
    {
        Context.Dispatcher.Post(RefreshRotationView);
    }

    private void RefreshRotationView()
    {
        var snapshot = Context.MapRotation.Snapshot;
        var primary = snapshot.Current;
        var activeHost = Context.RoomSession.Current?.HostSettings ?? Context.LanSession.Current?.Settings;
        var hasActiveRoom = activeHost is not null;
        var pending = hasActiveRoom && !SameMap(primary, activeHost!.Level, activeHost.Mode);
        var modeText = MapCatalog.ModeDisplayName(primary.Mode);

        PrimaryLabel = hasActiveRoom ? T("当前地图") : T("开局地图");
        PrimaryMapText = MapCatalog.DisplayName(primary.Level);
        if (pending)
        {
            PrimaryRoundText = F("{0} · {1} 回合 · 下一次“开始下一回合”生效",
                modeText, primary.NormalizedRounds);
        }
        else if (hasActiveRoom)
        {
            PrimaryRoundText = F("{0} · 第 {1} / {2} 回合 · 换边第 {3} / 2 局",
                modeText, snapshot.CurrentRound, primary.NormalizedRounds, snapshot.CurrentMatch);
        }
        else
        {
            PrimaryRoundText = F("{0} · {1} 回合 · 开房时使用", modeText, primary.NormalizedRounds);
        }
        PrimaryHint = hasActiveRoom
            ? T("修改后在下一次“开始下一回合”生效，不会立即重载运行中的地图。")
            : T("开房时使用；不能删除，也不能为空。");
        PrimaryBadgeText = IsEditingPrimary ? T("编辑中") : pending ? T("待应用修改") :
            hasActiveRoom ? T("运行中") : T("自动载入");
        PrimaryBadgeSeverity = IsEditingPrimary || pending ? RuntimeStatusSeverity.Warning :
            hasActiveRoom ? RuntimeStatusSeverity.Success : RuntimeStatusSeverity.Neutral;
        OnPropertyChanged(nameof(HasActiveRoom));
        OnPropertyChanged(nameof(EditingTitle));

        var items = snapshot.Queue
            .Select((entry, index) => new RotationQueueItemViewModel(entry, index, RemoveQueueItem))
            .ToList();
        QueueItems = items;
        EmptyQueueSlots = BuildEmptySlots(snapshot.Queue.Count);
        PathNodes = BuildPathNodes(snapshot);
        OnPropertyChanged(nameof(HasQueueItems));
        OnPropertyChanged(nameof(QueueSummaryText));
        OnPropertyChanged(nameof(HasPathOverflow));
        OnPropertyChanged(nameof(PathOverflowText));
        OnPropertyChanged(nameof(PathCurrentCycleValue));
        OnPropertyChanged(nameof(PathQueueValue));
        LoadThumbnailsAsync(primary.Level, items);
    }

    private static IReadOnlyList<RotationEmptyQueueSlotViewModel> BuildEmptySlots(int queueCount)
    {
        var firstEmpty = Math.Min(queueCount, VisibleQueueSlots);
        if (firstEmpty >= VisibleQueueSlots)
            return Array.Empty<RotationEmptyQueueSlotViewModel>();
        var slots = new List<RotationEmptyQueueSlotViewModel>(VisibleQueueSlots - firstEmpty);
        for (var slot = firstEmpty + 1; slot <= VisibleQueueSlots; slot++)
            slots.Add(new RotationEmptyQueueSlotViewModel(slot, slot == firstEmpty + 1));
        return slots;
    }

    private static IReadOnlyList<RotationPathNodeViewModel> BuildPathNodes(MapRotationSnapshot snapshot)
    {
        var visibleQueue = Math.Min(VisiblePathQueueNodes, snapshot.Queue.Count);
        var nodes = new List<RotationPathNodeViewModel>(visibleQueue + 1)
        {
            new(snapshot.Current, isCurrent: true, showArrow: snapshot.Queue.Count > 0, queueIndex: 0)
        };
        for (var index = 0; index < visibleQueue; index++)
        {
            nodes.Add(new RotationPathNodeViewModel(
                snapshot.Queue[index],
                isCurrent: false,
                showArrow: index < visibleQueue - 1 || snapshot.Queue.Count > VisiblePathQueueNodes,
                queueIndex: index + 1));
        }
        return nodes;
    }

    private void ReloadSelectorFromPrimary()
    {
        var primary = Context.MapRotation.Snapshot.Current;
        Selector.SelectModeAndMap(primary.Mode, primary.Level);
        Rounds = primary.NormalizedRounds;
    }

    private void RemoveQueueItem(int index)
    {
        if (Context.MapRotation.RemoveAt(index))
        {
            RefreshRotationView();
            SetStatus("已从后续轮换移除地图。", RuntimeStatusSeverity.Neutral);
        }
    }

    private async void LoadThumbnailsAsync(string? primaryLevel, IReadOnlyList<RotationQueueItemViewModel> items)
    {
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _thumbnailCts.Token;
        try
        {
            if (!string.IsNullOrWhiteSpace(primaryLevel))
                PrimaryMapThumbnail = await MapImageCache.GetAsync(primaryLevel, 220).ConfigureAwait(true);
            else
                PrimaryMapThumbnail = null;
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
        RefreshRotationView();
    }

    private void RaiseInteractiveState()
    {
        OnPropertyChanged(nameof(IsBusy));
        EditPrimaryCommand.RaiseCanExecuteChanged();
        SavePrimaryCommand.RaiseCanExecuteChanged();
        CancelEditCommand.RaiseCanExecuteChanged();
        JoinQueueCommand.RaiseCanExecuteChanged();
        ClearQueueCommand.RaiseCanExecuteChanged();
    }

    private static bool SameMap(MapRotationEntry entry, string? level, string? mode) =>
        string.Equals(entry.Level, level, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(entry.Mode, mode, StringComparison.OrdinalIgnoreCase);

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Rotation command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync(T("游戏模式和地图"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.MapRotation.Changed -= OnRotationChanged;
        Context.RoomSession.Changed -= OnHostSessionChanged;
        Context.LanSession.Changed -= OnHostSessionChanged;
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        base.Dispose();
    }
}
