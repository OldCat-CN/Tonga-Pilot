using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class LanRoomViewModel : LocalizedViewModelBase
{
    private int _loadedRevision = -1;
    private bool _busy;
    private string _statusSource = "已加载局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;

    public LanRoomViewModel(LauncherContext context)
        : base(context, PageIds.LanRoom, "局域网房间控制")
    {
        Host = new HostSettingsViewModel(context);
        Host.SetUseProxyVisible(false);
        Parameters = new RoomControlParameterViewModel(context, online: false);
        RotationQueue = new RoomRotationQueueViewModel(context);
        Roster = new PlayerRosterViewModel(context,
            () => Context.RoomRoster.CurrentLevel ?? Context.LanSession.Current?.Settings.Level);
        StartNextRoundCommand = new AsyncRelayCommand(StartNextRoundAsync, () => HasSession && !_busy, HandleError);
        SaveDefaultsCommand = new AsyncRelayCommand(SaveDefaultsAsync, () => HasSession && !_busy, HandleError);
        OpenRotationCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Rotation));
        OpenServerSettingsCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.ServerSettings));
        OpenConsoleCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Console));
        OpenBotBehaviorCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.BotBehavior));
        OpenAppliedModsCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.AppliedMods));
        Context.ModLaunch.Changed += OnModLaunchChanged;
        CopyShareCodeCommand = new AsyncRelayCommand(CopyShareCodeAsync, () => HasSession, HandleError);
    }

    public HostSettingsViewModel Host { get; }
    public RoomControlParameterViewModel Parameters { get; }
    public RoomRotationQueueViewModel RotationQueue { get; }
    public PlayerRosterViewModel Roster { get; }
    public AsyncRelayCommand StartNextRoundCommand { get; }
    public AsyncRelayCommand SaveDefaultsCommand { get; }
    public AsyncRelayCommand OpenRotationCommand { get; }
    public AsyncRelayCommand OpenServerSettingsCommand { get; }
    public AsyncRelayCommand OpenConsoleCommand { get; }
    public AsyncRelayCommand OpenBotBehaviorCommand { get; }
    public AsyncRelayCommand OpenAppliedModsCommand { get; }
    public AsyncRelayCommand CopyShareCodeCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public bool HasSession => Context.LanSession.Current is not null;
    public bool ShowEmptyState => !HasSession;
    public string EmptyText => T("局域网房间控制仅在创建并广播局域网房间后可用。");
    public string AdapterCaption => T("局域网网卡");
    public string HostBadge => T("本机主持");
    public string ApplyNextRoundNote => T("房间参数和规则将在“开始下一回合”时应用。");
    public string RoomToolsTitle => T("房间工具");
    public string AppliedModsLabel => Context.ModLaunch.IsKnown
        ? F("已应用 MOD · {0}", Context.ModLaunch.Current?.Count ?? 0)
        : T("已应用 MOD");
    public string RoundActionsTitle => T("回合操作");
    public string ServerSettingsHint => T("规则、兵力与回合");
    public string BotBehaviorHint => T("行为参数与预设");
    public string ConsoleHint => T("服务器指令与日志");
    public string StartNextRoundLabel => T("开始下一回合");
    public string SaveDefaultsLabel => T("保存为房间默认设置");
    public string AdapterText
    {
        get
        {
            var snapshot = Context.LanSession.Current;
            return snapshot is null ? "—" : $"{snapshot.AdapterName}  ({snapshot.HostAddress}:{snapshot.GamePort})";
        }
    }
    public string ShareCodeCaption => T("查房码");
    public string ShareCodeText => Context.LanSession.Current?.ShareCode ?? "—";
    public string CopyShareCodeLabel => T("复制查房码");
    public string CrossSubnetQueryText => Context.Settings.AllowCrossSubnetLanQueries
        ? T("跨子网联机：允许")
        : T("跨子网联机：关闭");
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool IsBusy => _busy;

    public override void OnActivated()
    {
        base.OnActivated();
        ApplySession();
        Roster.OnActivated();
    }

    public override void OnDeactivated()
    {
        Roster.OnDeactivated();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            _loadedRevision = -1;
            Roster.OnAccessChanged(false);
            OnPropertyChanged(nameof(HasSession));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(AdapterText));
            OnPropertyChanged(nameof(ShareCodeText));
            OnPropertyChanged(nameof(CrossSubnetQueryText));
            CopyShareCodeCommand.RaiseCanExecuteChanged();
        }
    }

    private void ApplySession()
    {
        var snapshot = Context.LanSession.Current;
        if (snapshot is null)
        {
            _loadedRevision = -1;
            OnPropertyChanged(nameof(HasSession));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(AdapterText));
            OnPropertyChanged(nameof(ShareCodeText));
            OnPropertyChanged(nameof(CrossSubnetQueryText));
            CopyShareCodeCommand.RaiseCanExecuteChanged();
            StartNextRoundCommand.RaiseCanExecuteChanged();
            SaveDefaultsCommand.RaiseCanExecuteChanged();
            return;
        }
        if (Context.LanSession.Revision != _loadedRevision)
        {
            _loadedRevision = Context.LanSession.Revision;
            Host.Bind(snapshot.Settings, false, snapshot.Settings.Level, snapshot.Settings.Mode);
            SetStatus("已加载局域网房间。", RuntimeStatusSeverity.Neutral);
        }
        OnPropertyChanged(nameof(HasSession));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(AdapterText));
        OnPropertyChanged(nameof(ShareCodeText));
        OnPropertyChanged(nameof(CrossSubnetQueryText));
        CopyShareCodeCommand.RaiseCanExecuteChanged();
        StartNextRoundCommand.RaiseCanExecuteChanged();
        SaveDefaultsCommand.RaiseCanExecuteChanged();
    }

    private async Task StartNextRoundAsync()
    {
        if (_busy || !HasSession)
            return;
        var host = ReadCurrentHost(out var error);
        if (host is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("开始下一回合"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        ApplySavedServerValues(host);
        var snapshot = Context.LanSession.Current;
        if (snapshot is null)
            return;
        if (!await Context.Dialogs.ConfirmAsync(T("开始下一回合"),
                T("将按当前设置重新载入地图并切换当前游戏会话。"), T("开始下一回合"), T("取消")).ConfigureAwait(true))
            return;
        var rotationPlan = Context.MapRotation.PrepareNextHost(host);
        host = rotationPlan.Host;
        _busy = true;
        SetBusy();
        try
        {
            if (!await Context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            if (NavigateRequested is not null)
                await NavigateRequested(PageIds.LanRoom).ConfigureAwait(true);
            if (!Context.IsRconAuthenticated || Context.LanSession.Current is null)
                return;
            var sentRules = Context.ServerSettingsProfile.Clone();
            var result = await Context.Runtime.StartHostAsync(host, Context.ServerSettingsProfile, () =>
            {
                sentRules = Context.ServerSettingsProfile.Clone();
                LanRuntimeMode.ArmHost(Context.Paths, snapshot.RoomId, snapshot.GamePort, host.ServerName);
                Context.RoomRoster.Clear();
            }).ConfigureAwait(true);
            if (!Context.IsRconAuthenticated || Context.LanSession.Current is null)
                return;
            Context.LanSession.UpdateHosting(host, sentRules);
            if (!Context.MapRotation.CommitNextHost(rotationPlan))
                Context.Log.Warn("The map rotation changed while starting the next LAN round; the sent map was not committed to the rotation state.");
            _loadedRevision = Context.LanSession.Revision;
            Host.Bind(host, false, host.Level, host.Mode);
            PersistSentLevelMode(host);
            Context.Log.Info($"LAN room next-round command sent: mode={host.Mode}, level={host.Level}.");
            SetStatus(result.RulesConfirmed ? "已发送开始下一回合命令。" : "开图命令已发送，服务器规则回读未确认。",
                result.RulesConfirmed ? RuntimeStatusSeverity.Success : RuntimeStatusSeverity.Warning);
            if (!result.RulesConfirmed)
            {
                await Context.Dialogs.ShowMessageAsync(T("服务器设置"),
                    T("开图命令已发送，但服务器规则未获完整回读确认。房间可能正在加载，请查看运行时设置。本次操作不能确认规则已生效。"),
                    UserMessageKind.Warning).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Error("LAN room next-round command failed: " + ex.Message);
            SetStatus("发送开始下一回合命令失败。", RuntimeStatusSeverity.Error);
            await Context.Dialogs.ShowMessageAsync(T("开始下一回合"),
                T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            SetBusy();
        }
    }

    private async Task SaveDefaultsAsync()
    {
        if (_busy || !HasSession)
            return;
        var host = Host.Read(out var error);
        if (error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("保存为房间默认设置"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        try
        {
            ApplySavedServerValues(host);
            var room = LauncherRoomProfile.FromHostSettings(host);
            room.UseProxy = false;
            var rules = Context.ServerSettingsProfile.Clone();
            HostSettingsRuleSync.ApplyHostToRules(host, rules);
            Context.SaveRoomProfile(room);
            Context.SaveServerSettingsProfile(rules);
            SetStatus("设置已保存。", RuntimeStatusSeverity.Success);
            Context.Log.Info("Saved the LAN host room defaults.");
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not save LAN room defaults: " + ex.Message);
            await Context.Dialogs.ShowMessageAsync(T("保存为房间默认设置"),
                T("无法保存配置，请检查文件权限后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
    }

    private void PersistSentLevelMode(HostSettings host)
    {
        try
        {
            Context.RememberRoomMap(host.Level, host.Mode, false);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not persist the last sent LAN room level/mode: " + ex.Message);
        }
    }

    private async Task NavigateAsync(string pageId)
    {
        if (NavigateRequested is not null)
            await NavigateRequested(pageId).ConfigureAwait(true);
    }

    private async Task CopyShareCodeAsync()
    {
        var code = Context.LanSession.Current?.ShareCode;
        if (string.IsNullOrEmpty(code))
            return;
        try
        {
            await Context.Dialogs.CopyTextAsync(code).ConfigureAwait(true);
            SetStatus("已复制查房码: {0}", RuntimeStatusSeverity.Success, code);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not copy LAN share code: " + ex.Message);
            SetStatus("复制查房码失败，请稍后重试。", RuntimeStatusSeverity.Error);
        }
    }

    private void ApplySavedServerValues(HostSettings host)
    {
        var current = Context.LanSession.Current?.Settings;
        var saved = current ?? Context.RoomProfile.ToHostSettings(Context.ServerSettingsProfile);
        host.TickRate = saved.TickRate;
        host.DisablePreRound = saved.DisablePreRound;
        host.IsSpectator = saved.IsSpectator;
        host.UseProxy = false;
        HostSettingsRuleSync.ApplyRulesToHost(Context.ServerSettingsProfile, host);
    }

    private HostSettings? ReadCurrentHost(out string error)
    {
        var current = Context.LanSession.Current?.Settings;
        if (current is null)
        {
            error = T("局域网房间已关闭。");
            return null;
        }
        var host = new HostSettings
        {
            ServerName = Host.ServerName.Trim(),
            ServerPassword = Host.ServerPassword,
            Level = current.Level,
            Mode = current.Mode,
            MaxPlayers = current.MaxPlayers,
            TicketCountScale = current.TicketCountScale,
            RoundTimeLimit = current.RoundTimeLimit,
            TickRate = current.TickRate,
            DisablePreRound = current.DisablePreRound,
            IsSpectator = current.IsSpectator,
            UseProxy = false
        };
        if (string.IsNullOrWhiteSpace(host.ServerName))
        {
            error = T("请输入服务器名称。");
            return null;
        }
        ApplySavedServerValues(host);
        error = string.Empty;
        return host;
    }

    private void SetBusy()
    {
        OnPropertyChanged(nameof(IsBusy));
        StartNextRoundCommand.RaiseCanExecuteChanged();
        SaveDefaultsCommand.RaiseCanExecuteChanged();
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
        Host.RefreshLocalization();
        Parameters.RefreshLocalization();
        RotationQueue.RefreshLocalization();
        Roster.RaiseAllPropertiesChanged();
        OnPropertyChanged(nameof(ShareCodeCaption));
        OnPropertyChanged(nameof(CopyShareCodeLabel));
        OnPropertyChanged(nameof(CrossSubnetQueryText));
        OnPropertyChanged(nameof(AppliedModsLabel));
    }

    private void OnModLaunchChanged(object? sender, EventArgs e) =>
        Context.Dispatcher.Post(() => OnPropertyChanged(nameof(AppliedModsLabel)));

    private void HandleError(Exception ex)
    {
        Context.Log.Error("LAN room console command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.ModLaunch.Changed -= OnModLaunchChanged;
        Parameters.Dispose();
        RotationQueue.Dispose();
        Roster.Dispose();
        base.Dispose();
    }
}
