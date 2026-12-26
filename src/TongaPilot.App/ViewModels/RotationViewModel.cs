using System.Collections.ObjectModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed record RotationPreviewItem(string Header, string Details);

public sealed class RotationViewModel : LocalizedViewModelBase
{
    private string _rotationText = string.Empty;
    private double _rounds = 1;
    private IReadOnlyList<RotationPreviewItem> _previewItems = Array.Empty<RotationPreviewItem>();
    private string _previewMessage = string.Empty;
    private string _statusSource = "尚未发送地图轮换。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private CancellationTokenSource? _previewCts;
    private int _previewVersion;

    public RotationViewModel(LauncherContext context)
        : base(context, PageIds.Rotation, "地图轮换")
    {
        Selector = new HostSettingsViewModel(context);
        var initial = context.RoomSession.Current?.HostSettings ??
                      context.LanSession.Current?.Settings ??
                      context.RoomProfile.ToHostSettings(context.ServerSettingsProfile);
        Selector.SelectModeAndMap(initial.Mode, initial.Level);
        AddLineCommand = new AsyncRelayCommand(AddLineAsync, () => !_busy, HandleError);
        SendCommand = new AsyncRelayCommand(SendAsync, () => !_busy, HandleError);
        ClearCommand = new RelayCommand(Clear);
    }

    public HostSettingsViewModel Selector { get; }
    public AsyncRelayCommand AddLineCommand { get; }
    public AsyncRelayCommand SendCommand { get; }
    public RelayCommand ClearCommand { get; }
    public string Subtitle => T("每行：地图路径;模式;回合数。地图和模式只允许从下拉列表选择；发送会更新运行中的服务器。");
    public string ModeLabel => T("游戏模式");
    public string MapLabel => T("地图");
    public string RoundsLabel => T("回合数");
    public string AddLineLabel => T("添加一行");
    public string SendLabel => T("发送轮换");
    public string ClearLabel => T("清空编辑框");
    public string PreviewTitle => T("轮转可视化");
    public string PreviewEmptyText => T("添加地图行后在此预览轮转顺序。");
    public string RotationText
    {
        get => _rotationText;
        set
        {
            if (SetProperty(ref _rotationText, value ?? string.Empty))
                SchedulePreview();
        }
    }
    public double Rounds
    {
        get => _rounds;
        set => SetProperty(ref _rounds, double.IsNaN(value) ? 1 : Math.Clamp(Math.Round(value), 1, 50));
    }
    public IReadOnlyList<RotationPreviewItem> PreviewItems { get => _previewItems; private set => SetProperty(ref _previewItems, value); }
    public string PreviewMessage { get => _previewMessage; private set
        {
            if (SetProperty(ref _previewMessage, value ?? string.Empty))
                OnPropertyChanged(nameof(HasPreviewMessage));
        } }
    public bool HasPreviewMessage => !string.IsNullOrEmpty(_previewMessage);
    public bool HasPreviewItems => _previewItems.Count > 0;
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool IsBusy => _busy;

    public override void OnActivated()
    {
        base.OnActivated();
        _previewVersion++;
        UpdatePreview();
    }

    public override void OnDeactivated()
    {
        try { _previewCts?.Cancel(); } catch { }
        _previewCts?.Dispose();
        _previewCts = null;
        base.OnDeactivated();
    }

    private async Task AddLineAsync()
    {
        var map = Selector.Level;
        var mode = Selector.Mode;
        if (string.IsNullOrWhiteSpace(map) || string.IsNullOrWhiteSpace(mode))
        {
            await Context.Dialogs.ShowMessageAsync(T("地图轮换"), T("请先选择地图和游戏模式。"), UserMessageKind.Warning)
                .ConfigureAwait(true);
            return;
        }
        if (!BattlefieldModeCatalog.IsCompatible(map, mode))
        {
            await Context.Dialogs.ShowMessageAsync(T("地图轮换"), T("所选地图不支持当前游戏模式。"), UserMessageKind.Warning)
                .ConfigureAwait(true);
            return;
        }
        var line = $"{map};{mode};{(int)Math.Round(Rounds)}";
        RotationText = RotationText.Length == 0 || RotationText.EndsWith('\n')
            ? RotationText + line + "\n"
            : RotationText + "\n" + line + "\n";
    }

    private void Clear()
    {
        RotationText = string.Empty;
        SetStatus("已清空编辑框。", RuntimeStatusSeverity.Neutral);
    }

    private void SchedulePreview()
    {
        var version = Interlocked.Increment(ref _previewVersion);
        try { _previewCts?.Cancel(); } catch { }
        _previewCts?.Dispose();
        _previewCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _previewCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, token).ConfigureAwait(false);
                Context.Dispatcher.Post(() =>
                {
                    if (!token.IsCancellationRequested && version == Volatile.Read(ref _previewVersion))
                        UpdatePreview();
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void UpdatePreview()
    {
        if (string.IsNullOrWhiteSpace(RotationText))
        {
            PreviewItems = Array.Empty<RotationPreviewItem>();
            PreviewMessage = string.Empty;
            OnPropertyChanged(nameof(HasPreviewItems));
            return;
        }
        if (!TongaPilot.Core.RotationText.TryNormalize(RotationText, out var normalized, out var error) || error is not null)
        {
            PreviewItems = Array.Empty<RotationPreviewItem>();
            PreviewMessage = error is { } value ? FormatError(value) : string.Empty;
            OnPropertyChanged(nameof(HasPreviewItems));
            return;
        }
        var items = new List<RotationPreviewItem>();
        var index = 1;
        foreach (var line in normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(';');
            if (parts.Length != 3)
                continue;
            items.Add(new RotationPreviewItem(
                F("{0:00} · {1}", index++, MapCatalog.DisplayName(parts[0])),
                $"{MapCatalog.ModeDisplayName(parts[1])} · {F("{0} 回合", parts[2])}"));
        }
        PreviewItems = items;
        PreviewMessage = string.Empty;
        OnPropertyChanged(nameof(HasPreviewItems));
    }

    private string FormatError(RotationTextError error) => error.Kind switch
    {
        RotationTextErrorKind.Empty => T("请至少添加一行地图轮换。"),
        RotationTextErrorKind.IncompatiblePair => F("第 {0} 行的地图与游戏模式不匹配。", error.LineNumber),
        _ => F("第 {0} 行格式无效。每行需要：地图路径;模式;正整数回合数。", error.LineNumber)
    };

    private async Task SendAsync()
    {
        if (_busy)
            return;
        if (!TongaPilot.Core.RotationText.TryNormalize(RotationText, out var normalized, out var error) || error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("地图轮换"),
                error is { } value ? FormatError(value) : T("请至少添加一行地图轮换。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        var lines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        if (!await Context.Dialogs.ConfirmAsync(T("地图轮换"), F("发送 {0} 条地图轮换？", lines),
                T("发送轮换"), T("取消")).ConfigureAwait(true))
            return;
        _busy = true;
        SendCommand.RaiseCanExecuteChanged();
        AddLineCommand.RaiseCanExecuteChanged();
        try
        {
            if (!await Context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            await Context.Runtime.SendRconAsync(RconCommands.MapRotation(normalized), Context.Lifetime).ConfigureAwait(true);
            Context.Log.Info($"Map rotation sent: {lines} entries.");
            SetStatus("{0:HH:mm:ss} 已发送 {1} 条地图轮换。", RuntimeStatusSeverity.Success, DateTime.Now, lines);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Map rotation send failed: " + ex.Message);
            SetStatus("{0:HH:mm:ss} 地图轮换发送失败。", RuntimeStatusSeverity.Error, DateTime.Now);
            await Context.Dialogs.ShowMessageAsync(T("地图轮换"),
                T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            SendCommand.RaiseCanExecuteChanged();
            AddLineCommand.RaiseCanExecuteChanged();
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
        UpdatePreview();
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Rotation command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync(T("地图轮换"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        try { _previewCts?.Cancel(); } catch { }
        _previewCts?.Dispose();
        base.Dispose();
    }
}
