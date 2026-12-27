using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed record RefreshRateChoice(int Value, string Display)
{
    public override string ToString() => Display;
}

/// <summary>
/// Shared host/room settings draft used by the online/LAN setup pages and the
/// host room consoles. It is pure state and validation; the shared XAML
/// control renders it.
/// </summary>
public sealed class HostSettingsViewModel : ObservableObject
{
    private string _serverName = string.Empty;
    private string _serverPassword = string.Empty;
    private double _maxPlayers = 64;
    private double _ticketCountScale = 199;
    private double _roundTimeLimit = 100;
    private bool _disablePreRound = true;
    private bool _isSpectator;
    private bool _useProxy;
    private bool _useProxyVisible = true;
    private int _selectedGroupIndex;
    private int _selectedModeIndex;
    private int _selectedMapIndex;
    private int _selectedRefreshRateIndex = 1;
    private IReadOnlyList<MapChoice> _groupChoices = Array.Empty<MapChoice>();
    private IReadOnlyList<MapChoice> _modeChoices = Array.Empty<MapChoice>();
    private IReadOnlyList<MapChoice> _mapChoices = Array.Empty<MapChoice>();
    private IReadOnlyList<RefreshRateChoice> _refreshRateChoices = Array.Empty<RefreshRateChoice>();
    private bool _updating;

    public HostSettingsViewModel(LauncherContext context)
    {
        Context = context;
        RebuildRefreshRates();
        RebuildLocalizedLists(null, null, 60);
    }

    public LauncherContext Context { get; }

    public event EventHandler? Invalidated;

    public string ServerNameLabel => T("服务器名称");
    public string PasswordLabel => T("加入密码（可留空）");
    public string ModeLabel => T("游戏模式");
    public string MapLabel => T("地图");
    public string MaxPlayersLabel => T("最大玩家数");
    public string TicketCountLabel => T("兵力值 (TicketCountScale)");
    public string RoundTimeLabel => T("回合时间");
    public string RefreshRateLabel => T("刷新率");
    public string FlagsLabel => T("模式标志");
    public string DisablePreRoundLabel => T("禁用准备阶段");
    public string SpectatorLabel => T("主持者观战");
    public string UseProxyLabel => T("使用代理 (UseProxy)");
    public string TicketCountText => TicketCountScale <= 0 ? T("无限制") : $"{TicketCountScale:0} %";
    public string RoundTimeText => $"{RoundTimeLimit:0} %";
    public string MapHint
    {
        get
        {
            var value = Level;
            return string.IsNullOrEmpty(value)
                ? T("地图路径示例：Levels/MP/MP_Rotterdam/MP_Rotterdam")
                : F("显示名: {0}  |  将发送: {1}", MapCatalog.DisplayName(value), value);
        }
    }
    public string ModeHint
    {
        get
        {
            var value = Mode;
            return string.IsNullOrEmpty(value)
                ? T("游戏模式示例：Conquest0")
                : F("显示名: {0}  |  将发送: {1}", MapCatalog.ModeDisplayName(value), value);
        }
    }

    public string ServerName
    {
        get => _serverName;
        set
        {
            if (SetProperty(ref _serverName, value ?? string.Empty))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public string ServerPassword
    {
        get => _serverPassword;
        set
        {
            if (SetProperty(ref _serverPassword, value ?? string.Empty))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public IReadOnlyList<MapChoice> GroupChoices { get => _groupChoices; private set => SetProperty(ref _groupChoices, value); }
    public IReadOnlyList<MapChoice> ModeChoices { get => _modeChoices; private set => SetProperty(ref _modeChoices, value); }
    public IReadOnlyList<MapChoice> MapChoices { get => _mapChoices; private set => SetProperty(ref _mapChoices, value); }
    public IReadOnlyList<RefreshRateChoice> RefreshRateChoices { get => _refreshRateChoices; private set => SetProperty(ref _refreshRateChoices, value); }
    public bool HasModeVariants => ModeChoices.Count > 1;

    public int SelectedGroupIndex
    {
        get => _selectedGroupIndex;
        set
        {
            if (_updating || value < 0 || value >= GroupChoices.Count || value == _selectedGroupIndex)
                return;
            _selectedGroupIndex = value;
            RebuildModes(0);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ModeHint));
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    public int SelectedModeIndex
    {
        get => _selectedModeIndex;
        set
        {
            if (_updating || value < 0 || value >= ModeChoices.Count || value == _selectedModeIndex)
                return;
            _selectedModeIndex = value;
            RebuildMaps(null);
            UpdateFirestorm();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(ModeHint));
            OnPropertyChanged(nameof(MapHint));
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    public int SelectedMapIndex
    {
        get => _selectedMapIndex;
        set
        {
            if (_updating || value < 0 || value >= MapChoices.Count || value == _selectedMapIndex)
                return;
            _selectedMapIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Level));
            OnPropertyChanged(nameof(MapHint));
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    public string Mode => SelectedModeOrDefault();
    public string Level => SelectedMapOrDefault();
    public bool IsFirestormMode
    {
        get
        {
            var mode = Mode;
            return string.Equals(mode, "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(mode, "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(mode, "DakarSolo0", StringComparison.OrdinalIgnoreCase);
        }
    }
    public bool CanEditMaxPlayers => !IsFirestormMode;
    public double MaxPlayers
    {
        get => _maxPlayers;
        set => SetProperty(ref _maxPlayers, double.IsNaN(value) ? 64 : Math.Clamp(Math.Round(value), 1, 256));
    }
    public double TicketCountScale
    {
        get => _ticketCountScale;
        set
        {
            if (SetProperty(ref _ticketCountScale, double.IsNaN(value) ? 0 : Math.Clamp(Math.Round(value), 0, 300)))
            {
                OnPropertyChanged(nameof(TicketCountText));
                Invalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }
    public double RoundTimeLimit
    {
        get => _roundTimeLimit;
        set
        {
            if (SetProperty(ref _roundTimeLimit, double.IsNaN(value) ? 100 : Math.Clamp(Math.Round(value), 0, 500)))
            {
                OnPropertyChanged(nameof(RoundTimeText));
                Invalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }
    public int SelectedRefreshRateIndex
    {
        get => _selectedRefreshRateIndex;
        set
        {
            if (value < 0 || value >= RefreshRateChoices.Count)
                return;
            if (SetProperty(ref _selectedRefreshRateIndex, value))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public int TickRate => RefreshRateChoices.Count == 0 ? 60 :
        RefreshRateChoices[Math.Clamp(SelectedRefreshRateIndex, 0, RefreshRateChoices.Count - 1)].Value;
    public bool DisablePreRound
    {
        get => _disablePreRound;
        set
        {
            if (SetProperty(ref _disablePreRound, value))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public bool IsSpectator
    {
        get => _isSpectator;
        set
        {
            if (SetProperty(ref _isSpectator, value))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public bool UseProxy
    {
        get => _useProxy;
        set
        {
            if (SetProperty(ref _useProxy, value))
                Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }
    public bool UseProxyVisible { get => _useProxyVisible; set => SetProperty(ref _useProxyVisible, value); }

    public void SetUseProxyVisible(bool visible) => UseProxyVisible = visible;

    public void Bind(HostSettings host, bool useProxy, string? preferredLevel, string? preferredMode)
    {
        ArgumentNullException.ThrowIfNull(host);
        _updating = true;
        try
        {
            _maxPlayers = IsFirestormModeValue(host.Mode) ? 60 : 64;
            ServerName = host.ServerName;
            ServerPassword = host.ServerPassword;
            TicketCountScale = host.TicketCountScale;
            RoundTimeLimit = host.RoundTimeLimit;
            DisablePreRound = host.DisablePreRound;
            IsSpectator = host.IsSpectator;
            UseProxy = useProxy;
            SelectRefreshRate(host.TickRate);
            SelectModeAndMap(!string.IsNullOrWhiteSpace(host.Mode) ? host.Mode : preferredMode, preferredLevel);
        }
        finally
        {
            _updating = false;
        }
        OnPropertyChanged(nameof(MaxPlayers));
        OnPropertyChanged(nameof(CanEditMaxPlayers));
        OnPropertyChanged(nameof(ModeHint));
        OnPropertyChanged(nameof(MapHint));
        OnPropertyChanged(nameof(TicketCountText));
        OnPropertyChanged(nameof(RoundTimeText));
    }

    public void SelectModeAndMap(string? modeId, string? preferredMap)
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var mode = string.IsNullOrWhiteSpace(modeId) ? "Conquest0" : modeId;
            if (!BattlefieldModeCatalog.IsSelectableMode(mode))
                mode = "Conquest0";
            var groupIndex = TongaPilot.Application.Presentation.MapChoices.GroupIndexForMode(mode);
            RebuildLocalizedLists(mode, preferredMap, 60, rebuildRefreshRates: false);
        }
        finally
        {
            _updating = wasUpdating;
        }
        UpdateFirestorm();
        RaiseSelectionProperties();
    }

    public void RefreshSelectedValues()
    {
        var mode = Mode;
        var map = Level;
        RefreshLocalization();
        SelectModeAndMap(mode, map);
    }

    public void RefreshLocalization()
    {
        var mode = Mode;
        var map = Level;
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            RebuildLocalizedLists(mode, map, TickRate, rebuildRefreshRates: true);
            OnPropertyChanged(nameof(ServerNameLabel));
            OnPropertyChanged(nameof(PasswordLabel));
            OnPropertyChanged(nameof(ModeLabel));
            OnPropertyChanged(nameof(MapLabel));
            OnPropertyChanged(nameof(TicketCountLabel));
            OnPropertyChanged(nameof(RoundTimeLabel));
            OnPropertyChanged(nameof(RefreshRateLabel));
            OnPropertyChanged(nameof(FlagsLabel));
            OnPropertyChanged(nameof(DisablePreRoundLabel));
            OnPropertyChanged(nameof(SpectatorLabel));
            OnPropertyChanged(nameof(UseProxyLabel));
            OnPropertyChanged(nameof(ModeHint));
            OnPropertyChanged(nameof(MapHint));
            OnPropertyChanged(nameof(TicketCountText));
            OnPropertyChanged(nameof(RoundTimeText));
        }
        finally
        {
            _updating = wasUpdating;
        }
        RaiseSelectionProperties();
    }

    public HostSettings Read(out string? validationError)
    {
        validationError = null;
        var host = new HostSettings
        {
            ServerName = ServerName.Trim(),
            ServerPassword = ServerPassword,
            Level = Level,
            Mode = Mode,
            MaxPlayers = IsFirestormMode ? 60 : 64,
            TicketCountScale = (int)Math.Round(TicketCountScale),
            RoundTimeLimit = (int)Math.Round(RoundTimeLimit),
            TickRate = TickRate,
            DisablePreRound = DisablePreRound,
            IsSpectator = IsSpectator,
            UseProxy = UseProxy
        };
        if (string.IsNullOrWhiteSpace(host.ServerName))
            validationError = T("请输入服务器名称。");
        else if (string.IsNullOrWhiteSpace(host.Level))
            validationError = T("请选择地图。");
        else if (string.IsNullOrWhiteSpace(host.Mode))
            validationError = T("请选择游戏模式。");
        else if (!BattlefieldModeCatalog.IsCompatible(host.Level, host.Mode))
            validationError = T("所选地图不支持当前游戏模式。");
        return host;
    }

    private void RebuildLocalizedLists(string? mode, string? preferredMap, int tickRate, bool rebuildRefreshRates = true)
    {
        if (rebuildRefreshRates)
            RebuildRefreshRates();
        GroupChoices = TongaPilot.Application.Presentation.MapChoices.Groups();
        var selectedMode = BattlefieldModeCatalog.IsSelectableMode(mode) ? mode! : "Conquest0";
        var groupIndex = TongaPilot.Application.Presentation.MapChoices.GroupIndexForMode(selectedMode);
        _selectedGroupIndex = Math.Clamp(groupIndex, 0, Math.Max(0, GroupChoices.Count - 1));
        ModeChoices = TongaPilot.Application.Presentation.MapChoices.ModesForGroup(_selectedGroupIndex);
        _selectedModeIndex = 0;
        for (var i = 0; i < ModeChoices.Count; i++)
        {
            if (string.Equals(ModeChoices[i].Value, selectedMode, StringComparison.OrdinalIgnoreCase))
            {
                _selectedModeIndex = i;
                break;
            }
        }
        RebuildMaps(preferredMap);
        SelectRefreshRate(tickRate);
        OnPropertyChanged(nameof(GroupChoices));
        OnPropertyChanged(nameof(ModeChoices));
        OnPropertyChanged(nameof(HasModeVariants));
        OnPropertyChanged(nameof(MapChoices));
        OnPropertyChanged(nameof(RefreshRateChoices));
    }

    private void RebuildRefreshRates()
    {
        RefreshRateChoices = ServerRefreshRate.HostRefreshRates
            .Select(rate => new RefreshRateChoice(rate, $"{rate} Hz"))
            .ToList();
    }

    private void SelectRefreshRate(int tickRate)
    {
        var normalized = ServerRefreshRate.NormalizeHostRefreshRate(tickRate);
        for (var i = 0; i < RefreshRateChoices.Count; i++)
        {
            if (RefreshRateChoices[i].Value == normalized)
            {
                _selectedRefreshRateIndex = i;
                break;
            }
        }
    }

    private void RebuildModes(int preferredIndex)
    {
        _updating = true;
        try
        {
            ModeChoices = TongaPilot.Application.Presentation.MapChoices.ModesForGroup(_selectedGroupIndex);
            _selectedModeIndex = Math.Clamp(preferredIndex, 0, Math.Max(0, ModeChoices.Count - 1));
            RebuildMaps(null);
            OnPropertyChanged(nameof(ModeChoices));
            OnPropertyChanged(nameof(HasModeVariants));
            OnPropertyChanged(nameof(MapChoices));
            OnPropertyChanged(nameof(SelectedModeIndex));
            OnPropertyChanged(nameof(SelectedMapIndex));
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(Level));
            OnPropertyChanged(nameof(ModeHint));
            OnPropertyChanged(nameof(MapHint));
        }
        finally
        {
            _updating = false;
        }
        UpdateFirestorm();
    }

    private void RebuildMaps(string? preferredMap)
    {
        var mode = SelectedModeOrDefault();
        var maps = TongaPilot.Application.Presentation.MapChoices.MapsForMode(mode);
        MapChoices = maps;
        _selectedMapIndex = 0;
        if (!string.IsNullOrWhiteSpace(preferredMap))
        {
            var resolved = BattlefieldModeCatalog.ResolveMap(mode, preferredMap);
            for (var i = 0; i < maps.Count; i++)
            {
                if (string.Equals(maps[i].Value, resolved, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedMapIndex = i;
                    break;
                }
            }
        }
        OnPropertyChanged(nameof(MapChoices));
        OnPropertyChanged(nameof(SelectedMapIndex));
    }

    private void UpdateFirestorm()
    {
        if (IsFirestormMode)
        {
            _maxPlayers = 60;
        }
        else
        {
            _maxPlayers = 64;
        }
        OnPropertyChanged(nameof(MaxPlayers));
        OnPropertyChanged(nameof(CanEditMaxPlayers));
        OnPropertyChanged(nameof(IsFirestormMode));
    }

    private string SelectedModeOrDefault() =>
        ModeChoices.Count == 0 ? string.Empty :
        ModeChoices[Math.Clamp(_selectedModeIndex, 0, ModeChoices.Count - 1)].Value ?? string.Empty;

    private string SelectedMapOrDefault() =>
        MapChoices.Count == 0 ? string.Empty :
        MapChoices[Math.Clamp(_selectedMapIndex, 0, MapChoices.Count - 1)].Value ?? string.Empty;

    private static bool IsFirestormModeValue(string? mode) =>
        string.Equals(mode, "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarSolo0", StringComparison.OrdinalIgnoreCase);

    private void RaiseSelectionProperties()
    {
        OnPropertyChanged(nameof(SelectedGroupIndex));
        OnPropertyChanged(nameof(SelectedModeIndex));
        OnPropertyChanged(nameof(HasModeVariants));
        OnPropertyChanged(nameof(SelectedMapIndex));
        OnPropertyChanged(nameof(SelectedRefreshRateIndex));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(TickRate));
        OnPropertyChanged(nameof(ModeHint));
        OnPropertyChanged(nameof(MapHint));
        OnPropertyChanged(nameof(MaxPlayers));
        OnPropertyChanged(nameof(CanEditMaxPlayers));
        OnPropertyChanged(nameof(IsFirestormMode));
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}
