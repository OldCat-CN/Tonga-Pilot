using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class OnlineHostViewModel : LocalizedViewModelBase
{
    private bool _saveAsDefault = true;
    private bool _busy;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;

    public OnlineHostViewModel(LauncherContext context)
        : base(context, PageIds.OnlineSetup, "在线房间设置")
    {
        Host = new HostSettingsViewModel(context);
        Rules = new ServerRulesViewModel(context, compact: true);
        CreateCommand = new AsyncRelayCommand(CreateAsync, () => !_busy && HasRotationQueue, HandleError);
        SaveDefaultsCommand = new AsyncRelayCommand(SaveDefaultsAsync, () => !_busy, HandleError);
        OpenRotationCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Rotation));
        Context.MapRotation.Changed += OnRotationChanged;
        BindFromSettings();
    }

    public HostSettingsViewModel Host { get; }
    public ServerRulesViewModel Rules { get; }
    public AsyncRelayCommand CreateCommand { get; }
    public AsyncRelayCommand SaveDefaultsCommand { get; }
    public AsyncRelayCommand OpenRotationCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public string Subtitle => T("设置房间参数后创建在线对战。");
    public string CreateLabel => T("创建对战");
    public string SaveAsDefaultLabel => T("创建前保存为房间默认设置");
    public string SaveDefaultsLabel => T("保存为房间默认设置");
    public string RotationLabel => T("游戏模式和地图");
    public string Hint => T("创建会切换当前 BFV 会话。开服后的更新和重启操作位于房间控制页。");
    public string RotationRequiredText => T("请先设置游戏模式和地图");
    public bool SaveAsDefault { get => _saveAsDefault; set => SetProperty(ref _saveAsDefault, value); }
    public bool IsBusy => _busy;
    public bool HasRotationQueue => Context.MapRotation.Queue.Count > 0;
    public bool ShowRotationRequired => !HasRotationQueue;
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public bool HasStatus => _statusSource.Length > 0;
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;

    public void BindFromSettings()
    {
        var profile = Context.RoomProfile;
        var host = profile.ToHostSettings(Context.ServerSettingsProfile);
        host.UseProxy = profile.UseProxy;
        Host.Bind(host, profile.UseProxy, profile.Level, profile.Mode);
        Rules.BindLauncherValues(host);
    }

    public override void OnActivated()
    {
        Rules.OnActivated();
        base.OnActivated();
    }

    public override void OnDeactivated()
    {
        Rules.OnDeactivated();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            Rules.OnDeactivated();
    }

    public override async Task<bool> ConfirmCloseAsync() =>
        await Rules.ConfirmCloseAsync().ConfigureAwait(true);

    protected override void RefreshLocalization()
    {
        Host.RefreshLocalization();
        Rules.RefreshLanguage();
    }

    private async Task CreateAsync()
    {
        if (_busy)
            return;
        if (!HasRotationQueue)
        {
            SetStatus("请先设置游戏模式和地图", RuntimeStatusSeverity.Warning);
            return;
        }
        var host = Host.Read(out var error);
        if (error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("主机启动"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        if (!Context.MapRotation.TryPeekInitialHost(host, out host))
        {
            SetStatus("请先设置游戏模式和地图", RuntimeStatusSeverity.Warning);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("启动在线对战"),
                T("将使用当前设置创建房间，并切换当前游戏会话。"), T("创建在线对战"), T("取消")).ConfigureAwait(true))
            return;
        _busy = true;
        SetStatus("正在连接并创建在线房间…", RuntimeStatusSeverity.Neutral);
        try
        {
            if (!await Context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            if (!Context.IsRconAuthenticated)
                return;
            if (SaveAsDefault)
                SaveProfiles(host, showStatus: false);
            Rules.ApplyHostRuntimeOptions(host);
            var result = await Rules.StartHostAsync(host, Context.RoomRoster.Clear).ConfigureAwait(true);
            if (!Context.IsRconAuthenticated)
                return;
            Context.RoomSession.SetHosting(host);
            Context.MapRotation.CommitInitialHost();
            Context.Log.Info($"Online room created: mode={host.Mode}, level={host.Level}, maxPlayers={host.MaxPlayers}.");
            if (!result.RulesConfirmed)
            {
                SetStatus("开图命令已发送，服务器规则回读未确认。", RuntimeStatusSeverity.Warning);
                await Context.Dialogs.ShowMessageAsync(T("服务器设置"),
                    T("开图命令已发送，但服务器规则未获完整回读确认。房间可能正在加载，请查看运行时设置。本次操作不能确认规则已生效。"),
                    UserMessageKind.Warning).ConfigureAwait(true);
            }
            else
            {
                SetStatus("已发送创建房间命令。", RuntimeStatusSeverity.Success);
            }
            if (NavigateRequested is not null)
                await NavigateRequested(PageIds.RoomConsole).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Online room creation failed: " + ex.Message);
            SetStatus("操作失败，请确认游戏仍在运行后重试。", RuntimeStatusSeverity.Error);
            await Context.Dialogs.ShowMessageAsync(T("启动在线对战"),
                T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            RaiseAllPropertiesChanged();
            CreateCommand.RaiseCanExecuteChanged();
            SaveDefaultsCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task SaveDefaultsAsync()
    {
        var host = Host.Read(out var error);
        if (error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("主机启动"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        SaveProfiles(host, showStatus: true);
    }

    private void SaveProfiles(HostSettings host, bool showStatus)
    {
        try
        {
            Rules.ApplyHostRuntimeOptions(host);
            Rules.ApplyLauncherValues(host);
            var room = LauncherRoomProfile.FromHostSettings(host);
            room.UseProxy = host.UseProxy;
            var rules = Rules.BuildProfile();
            HostSettingsRuleSync.ApplyHostToRules(host, rules);
            Context.SaveRoomProfile(room);
            Context.SaveServerSettingsProfile(rules);
            Rules.AcceptSavedProfile(rules);
            Context.Log.Info("Saved the online room defaults and server rules.");
            if (showStatus)
                SetStatus("设置已保存。", RuntimeStatusSeverity.Success);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not save the online room defaults: " + ex.Message);
            SetStatus("无法保存配置，请检查文件权限后重试。", RuntimeStatusSeverity.Error);
        }
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    private void OnRotationChanged(object? sender, EventArgs args)
    {
        Context.Dispatcher.Post(() =>
        {
            OnPropertyChanged(nameof(HasRotationQueue));
            OnPropertyChanged(nameof(ShowRotationRequired));
            CreateCommand.RaiseCanExecuteChanged();
        });
    }

    private async Task NavigateAsync(string pageId)
    {
        if (NavigateRequested is not null)
            await NavigateRequested(pageId).ConfigureAwait(true);
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Online host command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.MapRotation.Changed -= OnRotationChanged;
        Rules.Dispose();
        base.Dispose();
    }
}
