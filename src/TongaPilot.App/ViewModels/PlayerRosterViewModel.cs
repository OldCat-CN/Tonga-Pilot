using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class PlayerRow : ObservableObject
{
    private string _kills = "—";
    private string _deaths = "—";
    private string _latency = "—";
    private int? _teamId;

    public PlayerRow(string name) => Name = name;
    public string Name { get; }
    public int? TeamId { get => _teamId; private set => SetProperty(ref _teamId, value); }
    public string Kills { get => _kills; private set => SetProperty(ref _kills, value); }
    public string Deaths { get => _deaths; private set => SetProperty(ref _deaths, value); }
    public string Latency { get => _latency; private set => SetProperty(ref _latency, value); }

    public void Update(RconRoomPlayer player)
    {
        TeamId = player.TeamId;
        Kills = string.IsNullOrWhiteSpace(player.Kills) ? "—" : player.Kills!;
        Deaths = string.IsNullOrWhiteSpace(player.Deaths) ? "—" : player.Deaths!;
        Latency = string.IsNullOrWhiteSpace(player.Latency) ? "—" : player.Latency!;
    }
}

/// <summary>
/// Shared host-only player/bot panel state. It pulls the thread-safe runtime
/// roster on a timer while active, updates rows in place for statistics-only
/// changes and rechecks host/auth gates before every action.
/// </summary>
public sealed class PlayerRosterViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly Func<string?> _levelProvider;
    private readonly DispatcherQueueRunner _dispatcher;
    private readonly ObservableCollection<PlayerRow> _team1 = new();
    private readonly ObservableCollection<PlayerRow> _team2 = new();
    private readonly ObservableCollection<PlayerRow> _unassigned = new();
    private RconRoomPlayer? _selectedPlayer;
    private string _selectedSource = string.Empty;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();
    private string _kickReason = string.Empty;
    private bool _busy;
    private bool _active;
    private bool _disposed;
    private CancellationTokenSource? _pollCts;
    private string _lastSnapshotSignature = string.Empty;
    private bool _hasData;
    private ImageSource? _team1Flag;
    private ImageSource? _team2Flag;
    private string _flagKey = string.Empty;

    public PlayerRosterViewModel(LauncherContext context, Func<string?> levelProvider)
    {
        _context = context;
        _levelProvider = levelProvider;
        _dispatcher = new DispatcherQueueRunner(context.Dispatcher);
        SwitchTeamCommand = new AsyncRelayCommand(SwitchTeamAsync, CanUseSelectedPlayer, HandleCommandError);
        KickPlayerCommand = new AsyncRelayCommand(KickAsync, CanUseSelectedPlayer, HandleCommandError);
        AddBotsCommand = new AsyncRelayCommand(AddBotsAsync, () => CanManageBots, HandleCommandError);
        RemoveBotsCommand = new AsyncRelayCommand(RemoveBotsAsync, () => CanManageBots, HandleCommandError);
    }

    public AsyncRelayCommand SwitchTeamCommand { get; }
    public AsyncRelayCommand KickPlayerCommand { get; }
    public AsyncRelayCommand AddBotsCommand { get; }
    public AsyncRelayCommand RemoveBotsCommand { get; }

    public ObservableCollection<PlayerRow> Team1Players => _team1;
    public ObservableCollection<PlayerRow> Team2Players => _team2;
    public ObservableCollection<PlayerRow> UnassignedPlayers => _unassigned;
    public string SectionTitle => T("当前玩家");
    public string CountText => _hasData ? F("{0} 名玩家", Team1Players.Count + Team2Players.Count + UnassignedPlayers.Count) :
        T("等待运行时推送");
    public string HintText
    {
        get
        {
            if (!_hasData)
                return T("尚未收到运行时推送的玩家状态。");
            if (UnassignedPlayers.Count > 0)
                return F("玩家状态来自运行时推送；仍有 {0} 名玩家未收到队伍信息。", UnassignedPlayers.Count);
            return T("玩家队伍随运行时状态自动同步；换边与踢出会立即影响当前房间。");
        }
    }
    public string Team1Title => MapFactions.FactionName(_context.RoomRoster.Team1FactionId, 1);
    public string Team2Title => MapFactions.FactionName(_context.RoomRoster.Team2FactionId, 2);
    public string Team1CountText => $"{Team1Players.Count}";
    public string Team2CountText => $"{Team2Players.Count}";
    public ImageSource? Team1Flag
    {
        get => _team1Flag;
        private set
        {
            if (!SetProperty(ref _team1Flag, value))
                return;
            OnPropertyChanged(nameof(HasTeam1Flag));
        }
    }
    public ImageSource? Team2Flag
    {
        get => _team2Flag;
        private set
        {
            if (!SetProperty(ref _team2Flag, value))
                return;
            OnPropertyChanged(nameof(HasTeam2Flag));
        }
    }
    public bool HasTeam1Flag => _team1Flag is not null;
    public bool HasTeam2Flag => _team2Flag is not null;
    public string UnassignedTitle => T("未分队或旁观");
    public string PlayerColumnHeader => T("玩家");
    public string KillsColumnHeader => T("击杀");
    public string DeathsColumnHeader => T("阵亡");
    public string LatencyColumnHeader => T("延迟");
    public string KickReasonPlaceholder => T("踢出原因（可选）");
    public string SwitchTeamLabel => T("换边");
    public string KickLabel => T("踢出玩家");
    public string AddBotsLabel => T("新增 Bot");
    public string RemoveBotsLabel => T("移除 Bot");
    public bool HasData => _hasData;
    public bool HasUnassigned => UnassignedPlayers.Count > 0;
    public bool HasSelectedPlayer => _selectedPlayer is not null;
    public string SelectedPlayerText => _selectedPlayer is null ? string.Empty : F("已选择 {0}", _selectedPlayer.Name);
    public string MemberActionsTitle => T("成员操作");
    public string KickReason { get => _kickReason; set => SetProperty(ref _kickReason, value ?? string.Empty); }
    public bool CanSwitchTeam => CanUseSelectedPlayer();
    public bool CanKick => CanUseSelectedPlayer();
    public bool CanManageBots => !_busy && _context.IsRconAuthenticated && _context.IsHosting &&
                                 BotManagementAvailable();
    public bool CanOpenBotBehavior
    {
        get
        {
            var instance = BotInstanceDirectory();
            if (string.IsNullOrWhiteSpace(instance) || !Directory.Exists(instance))
                return false;
            try
            {
                return BotPluginInstaller.InspectCompatibility(Path.Combine(instance, "plugins", "Tonga-Bots"))
                    .Supports(BotPluginCapability.BehaviorControl);
            }
            catch { return false; }
        }
    }

    private bool BotManagementAvailable()
    {
        var instance = BotInstanceDirectory();
        if (string.IsNullOrWhiteSpace(instance))
            return false;
        try
        {
            return BotPluginInstaller.InspectCompatibility(Path.Combine(instance, "plugins", "Tonga-Bots"))
                .Supports(BotPluginCapability.BotManagement);
        }
        catch { return false; }
    }
    public string StatusText => _statusSource.Length == 0 ? string.Empty : Format(_statusSource, _statusArgs);
    public bool HasStatus => _statusSource.Length > 0;
    public string? SelectedPlayerName => _selectedPlayer?.Name;
    public string ResumeCommandLabel => T("开始下一回合");
    public string SaveDefaultsLabel => T("保存为房间默认设置");
    public string RotationLabel => T("游戏模式和地图");
    public string ServerSettingsLabel => T("服务器设置");
    public string BotBehaviorLabel => T("Bot 行为");
    public string ConsoleLabel => T("控制台");

    public void OnActivated()
    {
        _active = true;
        StartPolling();
        Refresh();
    }

    public void OnDeactivated()
    {
        _active = false;
        try { _pollCts?.Cancel(); } catch { }
        _pollCts?.Dispose();
        _pollCts = null;
    }

    public void OnAccessChanged(bool granted)
    {
        if (!granted)
        {
            _selectedPlayer = null;
            _selectedSource = string.Empty;
            _lastSnapshotSignature = string.Empty;
            _hasData = false;
            _flagKey = string.Empty;
            Team1Flag = null;
            Team2Flag = null;
            _team1.Clear();
            _team2.Clear();
            _unassigned.Clear();
            _statusSource = string.Empty;
        }
        Refresh();
    }

    public void SelectPlayer(string source, PlayerRow? row)
    {
        _selectedSource = row is null ? string.Empty : source;
        if (row is null)
        {
            _selectedPlayer = null;
        }
        else
        {
            var snapshot = _context.RoomRoster.Snapshot();
            _selectedPlayer = snapshot.FirstOrDefault(player =>
                string.Equals(player.Name, row.Name, StringComparison.OrdinalIgnoreCase));
        }
        OnPropertyChanged(nameof(HasSelectedPlayer));
        OnPropertyChanged(nameof(SelectedPlayerName));
        OnPropertyChanged(nameof(SelectedPlayerText));
        RaiseCommandStates();
    }

    public void Refresh()
    {
        if (_disposed)
            return;
        OnPropertyChanged(nameof(CanOpenBotBehavior));
        var snapshot = _context.RoomRoster.Snapshot();
        var hasData = _context.RoomRoster.LastUpdateUtc is not null;
        var signature = BuildSnapshotSignature(hasData, CurrentLevel, _context.RoomRoster.CurrentMode,
            _context.RoomRoster.Team1FactionId, _context.RoomRoster.Team2FactionId, snapshot);
        if (string.Equals(signature, _lastSnapshotSignature, StringComparison.Ordinal))
            return;

        var existing = _team1.Concat(_team2).Concat(_unassigned)
            .ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);
        var team1 = new List<PlayerRow>();
        var team2 = new List<PlayerRow>();
        var unassigned = new List<PlayerRow>();
        foreach (var player in snapshot)
        {
            if (!existing.TryGetValue(player.Name, out var row))
                row = new PlayerRow(player.Name);
            row.Update(player);
            if (player.TeamId == 1)
                team1.Add(row);
            else if (player.TeamId == 2)
                team2.Add(row);
            else
                unassigned.Add(row);
        }

        ObservableCollectionReconciler.Reconcile(_team1, team1);
        ObservableCollectionReconciler.Reconcile(_team2, team2);
        ObservableCollectionReconciler.Reconcile(_unassigned, unassigned);

        if (_selectedPlayer is not null && _selectedSource.Length > 0)
        {
            _selectedPlayer = snapshot.FirstOrDefault(player =>
                string.Equals(player.Name, _selectedPlayer.Name, StringComparison.OrdinalIgnoreCase));
            if (_selectedPlayer is null)
                _selectedSource = string.Empty;
        }
        _lastSnapshotSignature = signature;
        _hasData = hasData;
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(Team1CountText));
        OnPropertyChanged(nameof(Team2CountText));
        OnPropertyChanged(nameof(Team1Title));
        OnPropertyChanged(nameof(Team2Title));
        UpdateFactionFlags();
        OnPropertyChanged(nameof(UnassignedTitle));
        OnPropertyChanged(nameof(HasUnassigned));
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(SelectedPlayerName));
        OnPropertyChanged(nameof(HasSelectedPlayer));
        OnPropertyChanged(nameof(SelectedPlayerText));
        RaiseCommandStates();
    }

    private static string BuildSnapshotSignature(
        bool hasData,
        string level,
        string? mode,
        int? team1Faction,
        int? team2Faction,
        IReadOnlyList<RconRoomPlayer> snapshot)
    {
        var builder = new StringBuilder();
        builder.Append(hasData ? '1' : '0').Append('\n')
            .Append(level).Append('\n')
            .Append(mode ?? string.Empty).Append('\n')
            .Append(team1Faction?.ToString() ?? "-").Append('|')
            .Append(team2Faction?.ToString() ?? "-").Append('\n');
        foreach (var player in snapshot)
        {
            builder.Append(player.Name.ToLowerInvariant()).Append('|')
                .Append(player.TeamId?.ToString() ?? "-").Append('|')
                .Append(player.Kills ?? string.Empty).Append('|')
                .Append(player.Deaths ?? string.Empty).Append('|')
                .Append(player.Latency ?? string.Empty).Append(';');
        }
        return builder.ToString();
    }

    private void StartPolling()
    {
        try { _pollCts?.Cancel(); } catch { }
        _pollCts?.Dispose();
        _pollCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var token = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(750));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    _dispatcher.Post(() => { if (_active && !_disposed) Refresh(); });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private string CurrentLevel =>
        _context.RoomRoster.CurrentLevel ?? _levelProvider() ?? _context.RoomSession.Current?.HostSettings.Level ??
        _context.LanSession.Current?.Settings.Level ?? string.Empty;

    private async void UpdateFactionFlags()
    {
        var team1Faction = _context.RoomRoster.Team1FactionId;
        var team2Faction = _context.RoomRoster.Team2FactionId;
        var key = $"{team1Faction?.ToString() ?? "-"}|{team2Faction?.ToString() ?? "-"}";
        if (string.Equals(key, _flagKey, StringComparison.Ordinal))
            return;
        _flagKey = key;
        Team1Flag = null;
        Team2Flag = null;
        try
        {
            var first = await FactionFlagCache.GetAsync(team1Faction);
            var second = await FactionFlagCache.GetAsync(team2Faction);
            if (_disposed)
                return;
            if (team1Faction == _context.RoomRoster.Team1FactionId)
                Team1Flag = first;
            if (team2Faction == _context.RoomRoster.Team2FactionId)
                Team2Flag = second;
        }
        catch
        {
        }
    }

    private string BotInstanceDirectory()
    {
        var configured = _context.Settings.BotServerInstancePath?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;
        if (File.Exists(_context.Settings.BfvPath))
            return Path.GetDirectoryName(_context.Settings.BfvPath) ?? string.Empty;
        return string.Empty;
    }

    private IReadOnlyList<string> BotTeamOptions() =>
        MapFactions.BotTeamOptionNames(_context.RoomRoster.Team1FactionId, _context.RoomRoster.Team2FactionId);

    private bool CanUseSelectedPlayer() =>
        LauncherAccessPolicy.CanRequestPlayerControl(_busy, _selectedPlayer is not null,
            _context.IsRconAuthenticated, _context.IsHosting);

    private bool CanControlSelectedPlayer() =>
        LauncherAccessPolicy.CanControlSelectedPlayer(_selectedPlayer is not null,
            _context.IsRconAuthenticated, _context.IsHosting);

    private async Task SwitchTeamAsync()
    {
        var player = _selectedPlayer;
        if (player is null)
            return;
        if (!await _context.Dialogs.ConfirmAsync(T("房间控制"),
                F("将玩家“{0}”切换到另一队伍？", player.Name), T("换边"), T("取消")).ConfigureAwait(true))
            return;
        await RunPlayerActionAsync("换边", player.Name, RconCommands.SwitchTeam(player.Name)).ConfigureAwait(true);
    }

    private async Task KickAsync()
    {
        var player = _selectedPlayer;
        if (player is null)
            return;
        if (!await _context.Dialogs.ConfirmAsync(T("房间控制"),
                F("踢出玩家“{0}”？", player.Name), T("踢出玩家"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;
        await RunPlayerActionAsync("踢出", player.Name, RconCommands.KickPlayer(player.Name, KickReason)).ConfigureAwait(true);
        KickReason = string.Empty;
    }

    private async Task RunPlayerActionAsync(string source, string playerName, System.Text.Json.Nodes.JsonObject command)
    {
        _busy = true;
        RaiseCommandStates();
        try
        {
            if (!await _context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            // _busy already prevents re-entry; only the live player, RCON and host
            // preconditions may reject the action after the confirmation dialog.
            if (!CanControlSelectedPlayer())
                return;
            await _context.Runtime.SendRconAsync(command, _context.Lifetime).ConfigureAwait(true);
            _context.Log.Info($"Room {source} command sent for player='{playerName}'.");
            SetStatus("{0:HH:mm:ss} 已发送{1}命令：{2}", DateTime.Now, source, playerName);
        }
        catch (Exception ex)
        {
            _context.Log.Error($"Room {source} command failed: {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}命令发送失败", DateTime.Now, source);
            await _context.Dialogs.ShowMessageAsync(T("房间控制"),
                T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            RaiseCommandStates();
        }
    }

    private async Task AddBotsAsync()
    {
        if (!CanManageBots)
            return;
        var teamOptions = BotTeamOptions();
        var selection = await _context.Dialogs.PromptBotActionAsync(T("新增 Bot"),
            T("新增后更新本局补员目标，受 Bot 总数上限限制。均衡时优先补充人少的一方。"),
            T("新增 Bot"), teamOptions).ConfigureAwait(true);
        if (selection is null)
            return;
        var count = selection.Count;
        var teamChoice = selection.Team;
        await RunBotActionAsync("新增 Bot", async bridge =>
        {
            var added = await bridge.AddBotsAsync(count, teamChoice, _context.Lifetime).ConfigureAwait(true);
            SetStatus("{0:HH:mm:ss} 已请求新增 {1}/{2} 个 Bot", DateTime.Now, added, count);
            if (added < count)
            {
                await _context.Dialogs.ShowMessageAsync(T("房间控制"),
                    added == 0 ? T("已达到插件 Bot 总数上限，未排入新增请求。") :
                        F("受插件 Bot 总数上限影响，本次仅请求新增 {0}/{1} 个 Bot。", added, count),
                    UserMessageKind.Information).ConfigureAwait(true);
            }
        }).ConfigureAwait(true);
    }

    private async Task RemoveBotsAsync()
    {
        if (!CanManageBots)
            return;
        var teamOptions = BotTeamOptions();
        var selection = await _context.Dialogs.PromptBotActionAsync(T("移除 Bot"),
            T("只移除 Bot，并降低本局补员目标。均衡时优先从人数较多的一方移除。"),
            T("移除 Bot"), teamOptions).ConfigureAwait(true);
        if (selection is null)
            return;
        var count = selection.Count;
        var teamChoice = selection.Team;
        await RunBotActionAsync("移除 Bot", async bridge =>
        {
            var result = await bridge.RemoveBotsAsync(count, teamChoice, _context.Lifetime).ConfigureAwait(true);
            SetStatus("{0:HH:mm:ss} 已移除 {1}/{2} 个 Bot（{3} {4}，{5} {6}）",
                DateTime.Now, result.Removed, count,
                teamOptions[1], result.Team1Removed, teamOptions[2], result.Team2Removed);
            if (result.Removed < count)
            {
                await _context.Dialogs.ShowMessageAsync(T("房间控制"),
                    result.Removed == 0 ? T("所选队伍没有可移除的 Bot，或游戏未能移除 Bot。") :
                        F("请求移除 {0} 个 Bot，实际移除 {1} 个（{2} {3}，{4} {5}）。",
                            count, result.Removed,
                            teamOptions[1], result.Team1Removed, teamOptions[2], result.Team2Removed),
                    UserMessageKind.Information).ConfigureAwait(true);
            }
        }).ConfigureAwait(true);
    }

    private async Task RunBotActionAsync(string action, Func<BotBehaviorBridge, Task> operation)
    {
        if (_busy || !CanManageBots)
            return;
        var instance = BotInstanceDirectory();
        if (string.IsNullOrWhiteSpace(instance))
            return;
        _busy = true;
        RaiseCommandStates();
        try
        {
            if (!await _context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            if (!_context.IsRconAuthenticated || !_context.IsHosting)
                return;
            await operation(new BotBehaviorBridge(instance)).ConfigureAwait(true);
        }
        catch (BotCountRemovalUnsupportedException ex)
        {
            _context.Log.Warn(ex.Message);
            SetStatus("{0:HH:mm:ss} 人机插件需要更新，未发送移除请求", DateTime.Now);
            await _context.Dialogs.ShowMessageAsync(T("移除 Bot"),
                T("当前插件可以新增 Bot，但不支持按数量和阵营移除。未发送移除请求。\n\n请在本局结束后完全退出 BFV，回到启动页安装最新的人机插件，再重新开局。"),
                UserMessageKind.Warning).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            SetStatus("{0:HH:mm:ss} {1}操作已取消，结果尚未确认", DateTime.Now, action);
        }
        catch (TimeoutException)
        {
            SetStatus("{0:HH:mm:ss} 未收到 Bot 插件确认，请确认插件已在当前局内加载", DateTime.Now);
            await _context.Dialogs.ShowMessageAsync(T("房间控制"),
                T("没有收到 Bot 插件确认。请确认运行实例目录正确，并在当前房间中加载了带启动器桥接的 Tonga-Bots 插件。"),
                UserMessageKind.Warning).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Error($"Room Bot {action} failed: {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}失败，请检查插件和目录设置", DateTime.Now, action);
            await _context.Dialogs.ShowMessageAsync(T("房间控制"),
                T("Bot 操作失败，请查看启动器日志并确认插件版本。"), UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            RaiseCommandStates();
        }
    }

    private void SetStatus(string source, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
    }

    private void RaiseCommandStates()
    {
        SwitchTeamCommand.RaiseCanExecuteChanged();
        KickPlayerCommand.RaiseCanExecuteChanged();
        AddBotsCommand.RaiseCanExecuteChanged();
        RemoveBotsCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanSwitchTeam));
        OnPropertyChanged(nameof(CanKick));
        OnPropertyChanged(nameof(CanManageBots));
    }

    private void HandleCommandError(Exception ex)
    {
        _context.Log.Error("Room player command failed: " + ex.Message);
        _ = _context.Dialogs.ShowMessageAsync(T("房间控制"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
    private static string Format(string source, object?[] args) =>
        args.Length == 0 ? T(source) : F(source, args);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        OnDeactivated();
    }
}
