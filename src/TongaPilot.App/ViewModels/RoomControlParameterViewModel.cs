using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

/// <summary>
/// Live room information shown above the host controls. It reads the active
/// host session and the runtime roster instead of the editable host draft.
/// </summary>
public sealed class RoomControlParameterViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly bool _online;
    private readonly HostSettingsViewModel? _draftHost;
    private CancellationTokenSource? _thumbnailCts;
    private string _thumbnailMap = string.Empty;
    private ImageSource? _mapThumbnail;
    private bool _hasRoom;
    private RoomMapPreviewPhase _mapPhase = RoomMapPreviewPhase.Preview;
    private string _roomName = "—";
    private string _mapPreviewName = "—";
    private string _mapPreviewCode = string.Empty;
    private string _modeText = "—";
    private string _playersText = "—";
    private string _maxPlayersText = "—";
    private string _tickRateText = "—";
    private string _passwordText = "—";

    public RoomControlParameterViewModel(LauncherContext context, bool online, HostSettingsViewModel? draftHost = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _online = online;
        _draftHost = draftHost;
        _context.RoomSession.Changed += OnSessionChanged;
        _context.LanSession.Changed += OnSessionChanged;
        _context.MapRotation.Changed += OnRotationChanged;
        _context.RoomRoster.Changed += OnRosterChanged;
        if (_draftHost is not null)
            _draftHost.Invalidated += OnDraftChanged;
        Refresh();
    }

    public string ParametersTitle => T("房间参数");
    public string ParametersSource => _draftHost is not null
        ? T("当前房间设置")
        : _online ? T("当前在线房间") : T("当前局域网房间");
    public string PlayersLabel => T("玩家");
    public string MaxPlayersLabel => T("最大玩家数");
    public string TickRateLabel => T("刷新率");
    public string PasswordLabel => T("房间密码");
    public string MapPreviewName => _mapPreviewName;
    public string MapPreviewCode => _mapPreviewCode;
    public string RoomName => _roomName;
    public string ModeText => _modeText;
    public string PlayersText => _playersText;
    public string MaxPlayersText => _maxPlayersText;
    public string TickRateText => _tickRateText;
    public string PasswordText => _passwordText;
    public bool HasRoom => _hasRoom;
    public bool IsMapLoading => _mapPhase == RoomMapPreviewPhase.Loading;
    public bool IsMapConfirmed => _mapPhase == RoomMapPreviewPhase.Current;
    public string MapStateText => _mapPhase switch
    {
        RoomMapPreviewPhase.Loading => T("游戏加载中"),
        RoomMapPreviewPhase.Current => T("当前地图"),
        _ => T("开局预览")
    };
    public RuntimeStatusSeverity MapStateSeverity => _mapPhase switch
    {
        RoomMapPreviewPhase.Loading => RuntimeStatusSeverity.Warning,
        RoomMapPreviewPhase.Current => RuntimeStatusSeverity.Success,
        _ => RuntimeStatusSeverity.Neutral
    };
    public string MapStateHint => T("缩略图、地图名和模式先按房间目标显示；运行时确认后标记为当前地图。");
    public ImageSource? MapThumbnail
    {
        get => _mapThumbnail;
        private set
        {
            if (ReferenceEquals(_mapThumbnail, value))
                return;
            _mapThumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMapThumbnail));
        }
    }

    public bool HasMapThumbnail => _mapThumbnail is not null;

    public void Refresh()
    {
        var activeHost = _online
            ? _context.RoomSession.Current?.HostSettings
            : _context.LanSession.Current?.Settings;
        var host = _draftHost?.Read(out _);
        if (host is null)
            host = activeHost;
        if (_draftHost is not null && activeHost is null)
        {
            var primary = _context.MapRotation.Snapshot.Current;
            host = host is null ? null : new HostSettings
            {
                ServerName = host.ServerName,
                ServerPassword = host.ServerPassword,
                Level = primary.Level,
                Mode = primary.Mode,
                MaxPlayers = HostSettings.DefaultMaxPlayersForMode(primary.Mode),
                TicketCountScale = host.TicketCountScale,
                RoundTimeLimit = host.RoundTimeLimit,
                TickRate = host.TickRate,
                DisablePreRound = host.DisablePreRound,
                IsSpectator = host.IsSpectator,
                UseProxy = host.UseProxy
            };
        }
        if (host is null)
        {
            _hasRoom = false;
            _roomName = "—";
            _mapPreviewName = "—";
            _mapPreviewCode = string.Empty;
            _modeText = "—";
            _playersText = "—";
            _maxPlayersText = "—";
            _tickRateText = "—";
            _passwordText = "—";
            _mapPhase = RoomMapPreviewPhase.Preview;
            _thumbnailMap = string.Empty;
            MapThumbnail = null;
            RaiseAllPropertiesChanged();
            return;
        }

        var hasActiveRoom = activeHost is not null;
        _hasRoom = true;
        _roomName = string.IsNullOrWhiteSpace(host.ServerName) ? "—" : host.ServerName;
        var preview = RoomMapPreview.Resolve(host, hasActiveRoom, _context.RoomRoster.CurrentLevel);
        _mapPhase = preview.Phase;
        var level = preview.Level;
        var mode = preview.Mode;
        _mapPreviewName = string.IsNullOrWhiteSpace(level) ? T("房间未广播") : MapCatalog.DisplayName(level);
        _mapPreviewCode = string.IsNullOrWhiteSpace(level) ? string.Empty : MapCatalog.LastSegment(level);
        _modeText = string.IsNullOrWhiteSpace(mode)
            ? T("房间未广播")
            : $"{MapCatalog.ModeDisplayName(mode)} · {mode}";
        var maxPlayers = HostSettings.DefaultMaxPlayersForMode(mode);
        var observedPlayers = _draftHost is null ? Math.Max(0, _context.RoomRoster.Count) : 0;
        _playersText = $"{Math.Min(observedPlayers, maxPlayers)}/{maxPlayers}";
        _maxPlayersText = maxPlayers.ToString();
        _tickRateText = ServerRefreshRate.GetDisplayHertz(host.TickRate) is int hz ? $"{hz} Hz" : T("房间未广播");
        _passwordText = string.IsNullOrWhiteSpace(host.ServerPassword) ? T("无密码") : T("有密码");
        RaiseAllPropertiesChanged();
        LoadThumbnailAsync(level);
    }

    public void RefreshLocalization() => RaiseAllPropertiesChanged();

    private async void LoadThumbnailAsync(string? level)
    {
        var map = level?.Trim() ?? string.Empty;
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var token = _thumbnailCts.Token;
        if (!string.Equals(_thumbnailMap, map, StringComparison.OrdinalIgnoreCase))
            MapThumbnail = null;
        _thumbnailMap = map;
        if (string.IsNullOrWhiteSpace(map))
        {
            MapThumbnail = null;
            return;
        }
        try
        {
            var image = await MapImageCache.GetAsync(map, 320).ConfigureAwait(true);
            if (!token.IsCancellationRequested && string.Equals(_thumbnailMap, map, StringComparison.OrdinalIgnoreCase))
                MapThumbnail = image;
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!token.IsCancellationRequested)
                MapThumbnail = null;
        }
    }

    private void OnSessionChanged(object? sender, EventArgs args) => _context.Dispatcher.Post(Refresh);
    private void OnRotationChanged(object? sender, EventArgs args) => _context.Dispatcher.Post(Refresh);
    private void OnRosterChanged(object? sender, EventArgs args) => _context.Dispatcher.Post(Refresh);
    private void OnDraftChanged(object? sender, EventArgs args) => _context.Dispatcher.Post(Refresh);

    private static string T(string source) => LauncherLocalization.T(source);

    public void Dispose()
    {
        _context.RoomSession.Changed -= OnSessionChanged;
        _context.LanSession.Changed -= OnSessionChanged;
        _context.MapRotation.Changed -= OnRotationChanged;
        _context.RoomRoster.Changed -= OnRosterChanged;
        if (_draftHost is not null)
            _draftHost.Invalidated -= OnDraftChanged;
        try { _thumbnailCts?.Cancel(); } catch { }
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
    }
}
