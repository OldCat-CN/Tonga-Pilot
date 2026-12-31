using System.ComponentModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class StartPageViewModel : LocalizedViewModelBase
{
    private string _customLaunchUriDraft;
    private bool _starting;
    private bool _cleaning;
    private readonly PropertyChangedEventHandler _serviceChangedHandler;
    private readonly EventHandler _modChangedHandler;

    public StartPageViewModel(LauncherContext context)
        : base(context, PageIds.Start, "启动", isFeaturePage: false)
    {
        Bot = new BotPluginService(context);
        Update = new LauncherUpdateService(context)
        {
            ExternalBusyCheck = () =>
                Bot.IsOperationRunning || Context.Runtime.IsRuntimeBusy ||
                Context.Runtime.IsWaitingForLaunch || Context.ModBuilder.IsBuilding
        };
        _customLaunchUriDraft = context.Settings.CustomLaunchUri;
        _serviceChangedHandler = (_, e) =>
        {
            if (UpdateProgressProperties.IsProgressFeedback(e.PropertyName))
                return;
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        };
        _modChangedHandler = (_, _) => Context.Dispatcher.Post(() =>
        {
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        });
        Bot.PropertyChanged += _serviceChangedHandler;
        Update.PropertyChanged += _serviceChangedHandler;
        Context.Mods.Changed += _modChangedHandler;
        Context.ModBuilder.Changed += _modChangedHandler;
        Context.Runtime.StatusChanged += OnRuntimeChanged;
        Context.Runtime.AccessChanged += OnAccessChanged;
        Context.Runtime.CleanupSuggestedChanged += OnRuntimeChanged;

        StartCommand = new AsyncRelayCommand(StartAsync, () => CanStartGame, HandleCommandError);
        CancelWaitCommand = new RelayCommand(CancelWait, () => Context.Runtime.IsWaitingForLaunch);
        CleanupCommand = new AsyncRelayCommand(CleanupAsync, () => CanCleanup, HandleCommandError);
        SelectSteamCommand = new AsyncRelayCommand(() => SelectLaunchMethodAsync(BfvLaunchMethod.Steam), () => !IsWaitingForLaunch, HandleCommandError);
        SelectEaCommand = new AsyncRelayCommand(() => SelectLaunchMethodAsync(BfvLaunchMethod.Ea), () => !IsWaitingForLaunch, HandleCommandError);
        SelectCustomCommand = new AsyncRelayCommand(() => SelectLaunchMethodAsync(BfvLaunchMethod.Custom), () => !IsWaitingForLaunch, HandleCommandError);
        SaveCustomUriCommand = new AsyncRelayCommand(SaveCustomUriAsync, () => !IsWaitingForLaunch, HandleCommandError);
        OpenSettingsCommand = new AsyncRelayCommand(OpenSettingsAsync, () => true, HandleCommandError);
        OpenModsCommand = new AsyncRelayCommand(
            OpenModsAsync,
            () => !IsWaitingForLaunch && !_starting && !Context.ModBuilder.IsBuilding,
            HandleCommandError);
        InstallBotsCommand = new AsyncRelayCommand(InstallBotsAsync, () => !IsWaitingForLaunch && !Bot.IsOperationRunning && !Update.IsOperationRunning, HandleCommandError);
        BotPrimaryCommand = new AsyncRelayCommand(() => Bot.RunPrimaryActionAsync(), () => !IsWaitingForLaunch && !Bot.IsBusy && !Update.IsOperationRunning, HandleCommandError);
        BotUninstallCommand = new AsyncRelayCommand(() => Bot.UninstallAsync(), () => !IsWaitingForLaunch && Bot.CanRunUninstall, HandleCommandError);
        CheckUpdatesCommand = new AsyncRelayCommand(() => Update.CheckAsync(manual: true), () => Update.CanCheck && !Bot.IsOperationRunning, HandleCommandError);
        StartUpdateCommand = new AsyncRelayCommand(() => Update.StartUpdateAsync(), () => Update.CanUpdate, HandleCommandError);
        CancelUpdateCommand = new RelayCommand(() => Update.CancelDownload(), () => Update.CanCancel);
        OpenReleaseCommand = new AsyncRelayCommand(() => Update.OpenReleaseAsync(), () => Update.CanOpenRelease, HandleCommandError);
        _ = LoadAsync();
    }

    public BotPluginService Bot { get; }
    public LauncherUpdateService Update { get; }
    public AsyncRelayCommand StartCommand { get; }
    public RelayCommand CancelWaitCommand { get; }
    public AsyncRelayCommand CleanupCommand { get; }
    public AsyncRelayCommand SelectSteamCommand { get; }
    public AsyncRelayCommand SelectEaCommand { get; }
    public AsyncRelayCommand SelectCustomCommand { get; }
    public AsyncRelayCommand SaveCustomUriCommand { get; }
    public AsyncRelayCommand OpenSettingsCommand { get; }
    public AsyncRelayCommand OpenModsCommand { get; }
    public AsyncRelayCommand InstallBotsCommand { get; }
    public AsyncRelayCommand BotPrimaryCommand { get; }
    public AsyncRelayCommand BotUninstallCommand { get; }
    public AsyncRelayCommand CheckUpdatesCommand { get; }
    public AsyncRelayCommand StartUpdateCommand { get; }
    public RelayCommand CancelUpdateCommand { get; }
    public AsyncRelayCommand OpenReleaseCommand { get; }

    /// <summary>Set by the shell so view models never hold page instances.</summary>
    public Func<string, Task>? NavigateRequested { get; set; }

    public string VersionText => Context.Version.Display;
    public string StartStatusText => Context.Runtime.StartStatusText;
    public RuntimeStatusSeverity StartStatusSeverity => Context.Runtime.StartStatusSeverity;
    public bool IsWaitingForLaunch => Context.Runtime.IsWaitingForLaunch;
    public bool IsRuntimeAuthenticated => Context.Runtime.IsRconAuthenticated;
    public bool CanStartGame =>
        !IsWaitingForLaunch && !_starting && !_cleaning && !Context.Runtime.IsRuntimeBusy &&
        !Bot.IsOperationRunning && !Update.IsOperationRunning && !Context.ModBuilder.IsBuilding;
    public bool CanCancelWait => IsWaitingForLaunch;
    public bool CanCleanup => Context.Runtime.IsStartupCleanupSuggested && !Context.Runtime.IsRconAuthenticated &&
                              !Bot.IsOperationRunning && !Update.IsOperationRunning && !_cleaning;
    public bool ShowStartupCleanup => Context.Runtime.IsStartupCleanupSuggested && !Context.Runtime.IsRconAuthenticated;
    public bool IsCleanupBusy => _cleaning;
    public string PrimaryLaunchLabel =>
        !IsWaitingForLaunch && Context.Runtime.CanReusePendingLaunch ? T("继续等待") : T("启动游戏");
    public string PendingLaunchMethodName => Context.Runtime.PendingLaunchMethodName ?? string.Empty;
    public bool ShowPendingHint => !IsWaitingForLaunch && Context.Runtime.CanReusePendingLaunch;
    public string LaunchMethodSetting => BfvLaunchOptions.NormalizeSettingValue(Context.Settings.LaunchMethod);
    public bool IsSteamSelected =>
        LaunchMethodSetting == BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Steam) && IsSteamSelectable;
    public bool IsEaSelected =>
        LaunchMethodSetting == BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Ea) ||
        (LaunchMethodSetting == BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Steam) && !IsSteamSelectable);
    public bool IsCustomSelected => LaunchMethodSetting == BfvLaunchOptions.ToSettingValue(BfvLaunchMethod.Custom);
    public bool IsCustomMethod => IsCustomSelected;
    public string CurrentLaunchMethodText => BfvLaunchOptions.GetDisplayName(BfvLaunchOptions.Normalize(Context.Settings.LaunchMethod));
    public bool IsSteamSelectable =>
        BfvLaunchOptions.IsSteamLaunchAvailable(BfvLocator.DetectInstallKind(Context.Settings.BfvPath));
    public bool IsEaSelectable => true;
    public string CustomLaunchUri
    {
        get => _customLaunchUriDraft;
        set => SetProperty(ref _customLaunchUriDraft, value ?? string.Empty);
    }
    public bool HasCustomLaunchUriError => IsCustomMethod && !BfvLaunchOptions.IsValidCustomUri(Context.Settings.CustomLaunchUri);
    public string LaunchMenuTitle => T("选择启动方式");
    public string SteamMenuLabel => T("通过 Steam 启动");
    public string EaMenuLabel => T("通过 EA 启动");
    public string CustomMenuLabel => T("自定义");
    public string SteamLaunchUri => BfvLaunchOptions.SteamUri;
    public string EaLaunchUri => BfvLaunchOptions.EaUri;
    public string CustomUriHint => T("例如：steam://run/1238810");
    public string DefaultLaunchMethodLabel => T("默认");
    public string SteamUnavailableHint => T("未检测到 Steam 版 BFV，无法选择 Steam 启动。");
    public string CustomUriLabel => T("自定义启动 URI");
    public string SaveCustomUriLabel => T("保存");
    public string SettingsButtonLabel => T("设置与诊断");
    public string InstallBotsButtonLabel => Bot.InstallActionLabel;
    public string CleanupButtonLabel => T("清理后台进程");
    public string CancelWaitLabel => T("取消等待");
    public string CleanupSuggestionLabel => T("多次启动失败时可尝试清理；会结束 BFV / EA 后台进程。");
    public string BotSectionLabel => T("人机插件");
    public string UpdateSectionLabel => T("启动器更新");
    public string CheckUpdatesLabel => T("检查更新");
    public string OpenReleaseLabel => T("打开发布页");
    public string UpdateNowLabel => T("立即更新");
    public string CancelDownloadLabel => T("取消下载");
    public string CurrentVersionLabel => T("当前");
    public string LatestVersionLabel => T("最新");
    public string UninstallLabel => T("卸载");
    public string StartPageHeroSubtitle => T("Battlefield V 私有服务器启动器");
    public string StartPageHeroHint => T("先启动游戏，再进入在线或局域网模式。");
    public string UpdateSafetyHint => T("更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。");
    public string ModSectionLabel => T("MOD 状态");
    public string ModCountText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            return F("已启用 Mod：{0}", summary.Enabled);
        }
    }
    public bool HasModNotice
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            return (Context.ModBuilder.HasActiveBuild && Context.ModBuilder.GetActiveBuildInfo() is null) ||
                   (!Context.ModBuilder.HasActiveBuild && summary.Enabled > 0) ||
                   HasPendingBuildChanges() ||
                   summary.UpdatesAvailable > 0;
        }
    }
    public string ModUpdateText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            if (Context.ModBuilder.HasActiveBuild && Context.ModBuilder.GetActiveBuildInfo() is null)
                return T("已安装记录异常，请前往 MOD 管理页重新安装");
            if (!Context.ModBuilder.HasActiveBuild && summary.Enabled > 0)
                return T("已启用的插件尚未安装");
            if (HasPendingBuildChanges())
                return T("启用列表有尚未安装的更改");
            return summary.UpdatesAvailable > 0
                ? F("有 {0} 个已导入的新版本", summary.UpdatesAvailable)
                : string.Empty;
        }
    }
    public RuntimeStatusSeverity ModUpdateSeverity => HasModNotice ? RuntimeStatusSeverity.Warning : RuntimeStatusSeverity.Success;
    public string OpenModsLabel => T("MOD 管理");

    private bool HasPendingBuildChanges()
    {
        var active = Context.ModBuilder.GetActiveBuildInfo();
        if (active is null)
            return false;
        var selected = Context.Mods.Mods.Where(mod => mod.Enabled).ToArray();
        if (selected.Length != active.Mods.Count)
            return true;
        for (var index = 0; index < selected.Length; index++)
        {
            if (!string.Equals(selected[index].Id, active.Mods[index].Id, StringComparison.Ordinal) ||
                !string.Equals(selected[index].Sha256, active.Mods[index].Sha256, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public async Task InitializeAsync()
    {
        await Update.ShowStartupResultAsync().ConfigureAwait(true);
        if (Context.Settings.AutoCheckLauncherUpdates)
            _ = Update.CheckAsync(manual: false);
        _ = DiscoverGamePathAsync();
        _ = Bot.RefreshLocalStateAsync();
        _ = Bot.CheckAsync(manual: false);
    }

    private async Task LoadAsync()
    {
        // Cached manifest display is synchronous; no network call happens until InitializeAsync.
        await Task.CompletedTask;
    }

    private void RaiseCommandStates()
    {
        StartCommand.RaiseCanExecuteChanged();
        CancelWaitCommand.RaiseCanExecuteChanged();
        CleanupCommand.RaiseCanExecuteChanged();
        SelectSteamCommand.RaiseCanExecuteChanged();
        SelectEaCommand.RaiseCanExecuteChanged();
        SelectCustomCommand.RaiseCanExecuteChanged();
        SaveCustomUriCommand.RaiseCanExecuteChanged();
        InstallBotsCommand.RaiseCanExecuteChanged();
        BotPrimaryCommand.RaiseCanExecuteChanged();
        BotUninstallCommand.RaiseCanExecuteChanged();
        CheckUpdatesCommand.RaiseCanExecuteChanged();
        StartUpdateCommand.RaiseCanExecuteChanged();
        CancelUpdateCommand.RaiseCanExecuteChanged();
        OpenReleaseCommand.RaiseCanExecuteChanged();
        OpenModsCommand.RaiseCanExecuteChanged();
    }

    private async Task DiscoverGamePathAsync()
    {
        if (!string.IsNullOrWhiteSpace(Context.Settings.BfvPath))
            return;
        try
        {
            var found = await Task.Run(() => BfvLocator.FindInstalled()).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(found) || !string.IsNullOrWhiteSpace(Context.Settings.BfvPath))
                return;
            Context.Settings.BfvPath = found;
            Context.SaveSettings();
            RaiseAllPropertiesChanged();
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Automatic BFV discovery failed: " + ex.Message);
        }
    }

    private async Task StartAsync()
    {
        if (!CanStartGame)
            return;
        var wasRunningAtStart = BfvLocator.FindRunning() is not null;
        var candidateMods = ModManifest.Empty;
        var candidateKnown = true;
        if (BfvLaunchOptions.Normalize(Context.Settings.LaunchMethod) == BfvLaunchMethod.Custom &&
            !BfvLaunchOptions.IsValidCustomUri(Context.Settings.CustomLaunchUri))
        {
            await Context.Dialogs.ShowMessageAsync(T("启动游戏"),
                T("自定义 URI 无效。请输入包含 :// 的 ASCII URI（不支持 file://）。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        _starting = true;
        RaiseAllPropertiesChanged();
        try
        {
            if (HasPendingBuildChanges())
            {
                var modChoice = await Context.Dialogs.ChooseAsync(T("MOD 有尚未保存的更改"),
                    T("MOD 启用列表有尚未安装的更改。前往 MOD 管理页保存后将按新列表启动；舍弃更改将恢复为当前已安装的 MOD 配置并直接启动。"),
                    new[] { T("前往保存"), T("舍弃更改并启动"), T("取消") }).ConfigureAwait(true);
                if (modChoice == 0)
                {
                    await OpenModsAsync().ConfigureAwait(true);
                    return;
                }
                if (modChoice != 1)
                    return;
                var activeBuild = Context.ModBuilder.GetActiveBuildInfo();
                if (activeBuild is not null)
                {
                    Context.Mods.RestoreFromActiveBuild(activeBuild.Mods.Select(mod => mod.Id).ToArray());
                    Context.Log.Info("Pending MOD changes were discarded before launch.");
                }
            }
            string? launchArguments = null;
            if (Context.ModBuilder.HasActiveBuild)
            {
                var gamePath = BfvLocator.FindInstalled(Context.Settings.BfvPath);
                if (gamePath is null)
                {
                    await Context.Dialogs.ShowMessageAsync(T("MOD 启动"),
                        T("找不到 BFV 游戏目录。请先在“设置与诊断”中选择 bfv.exe。"),
                        UserMessageKind.Warning).ConfigureAwait(true);
                    return;
                }

                var launchMethod = BfvLaunchOptions.ResolveForSettings(
                    BfvLaunchOptions.Normalize(Context.Settings.LaunchMethod),
                    BfvLocator.DetectInstallKind(gamePath),
                    Context.Settings.CustomLaunchUri);
                if (!BfvLaunchOptions.SupportsLaunchArguments(launchMethod, Context.Settings.CustomLaunchUri))
                {
                    await Context.Dialogs.ShowMessageAsync(T("MOD 启动"),
                        T("带 MOD 启动时，自定义 URI 需使用 Steam 或 EA 游戏启动协议。"),
                        UserMessageKind.Warning).ConfigureAwait(true);
                    return;
                }

                if (BfvLocator.FindRunning() is not null)
                {
                    await Context.Dialogs.ShowMessageAsync(T("MOD 启动"),
                        T("请先完全退出 BFV，再使用已启用的 MOD 启动。"), UserMessageKind.Warning)
                        .ConfigureAwait(true);
                    return;
                }

                Context.Settings.BfvPath = gamePath;
                Context.SaveSettings();
                Context.Runtime.SetStartStatus("正在加载已安装的 MOD 数据…", RuntimeStatusSeverity.Info);
                var activeBuildInfo = Context.ModBuilder.GetActiveBuildInfo();
                var loadedMods = ModLaunchSession.TryFromBuiltMods(activeBuildInfo?.Mods);
                if (loadedMods is null)
                {
                    candidateKnown = false;
                }
                else
                {
                    candidateMods = loadedMods;
                }
                var modDataPath = await Context.ModBuilder.GetActiveModDataPathAsync(
                    gamePath, Context.Lifetime).ConfigureAwait(true)
                    ?? throw new InvalidOperationException("已安装的 MOD 数据不存在，请前往 MOD 管理页重新安装。");
                var launchPath = await Context.ModBuilder.PrepareLaunchPathAsync(
                    modDataPath, Context.Lifetime).ConfigureAwait(true);
                launchArguments = BfvLaunchOptions.GetModDataLaunchArguments(launchPath);
            }
            else if (Context.Mods.GetSummary().Enabled > 0)
            {
                var proceed = await Context.Dialogs.ConfirmAsync(T("MOD 尚未安装"),
                    T("已启用的插件尚未安装。继续启动将不加载 MOD；请先在 MOD 管理页点击“保存修改”应用。"),
                    T("继续启动"), T("取消"), defaultCancel: true).ConfigureAwait(true);
                if (!proceed)
                    return;
            }

            var started = await Context.Runtime.EnsureRuntimeAsync(launchArguments).ConfigureAwait(true);
            if (started)
            {
                if (!wasRunningAtStart)
                {
                    if (candidateKnown)
                        Context.ModLaunch.SetKnown(candidateMods);
                    else
                        Context.ModLaunch.SetUnknown();
                }
                else if (!Context.ModLaunch.IsKnown)
                {
                    // BFV was already running before this launcher attached. Its
                    // loaded data path cannot be proven, so do not claim a match.
                    Context.ModLaunch.SetUnknown();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closing the launcher cancels the surrounding page lifetime.
        }
        catch (Exception ex)
        {
            Context.Log.Error("MOD launch failed: " + ex.GetType().Name);
            Context.Runtime.SetStartStatus(ex.Message, RuntimeStatusSeverity.Error);
            await Context.Dialogs.ShowMessageAsync(T("MOD 启动"), ex.Message, UserMessageKind.Error)
                .ConfigureAwait(true);
        }
        finally
        {
            _starting = false;
            RaiseAllPropertiesChanged();
        }
    }

    private void CancelWait()
    {
        Context.Runtime.CancelLaunchWait();
        RaiseAllPropertiesChanged();
    }

    private async Task CleanupAsync()
    {
        if (!CanCleanup)
            return;
        var waiting = Context.Runtime.IsWaitingForLaunch;
        var parts = new List<string>();
        if (waiting)
            parts.Add(T("将先停止当前启动等待并恢复 EAAC。"));
        parts.Add(T("将结束当前正在运行的 BFV 与 EA 桌面端后台进程。"));
        parts.Add(T("正在进行的对局、主机房间和 EA 下载会中断。\n清理后，请重新点击“启动游戏”。"));
        parts.Add(T("不会结束 Steam，也不会结束 EAAC 服务。"));
        if (!await Context.Dialogs.ConfirmAsync(T("清理后台进程？"), string.Join("\n\n", parts),
                T("清理后台进程"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;
        _cleaning = true;
        RaiseAllPropertiesChanged();
        try
        {
            await Context.Runtime.CleanupBackgroundProcessesAsync().ConfigureAwait(true);
        }
        finally
        {
            _cleaning = false;
            RaiseAllPropertiesChanged();
        }
    }

    private async Task SelectLaunchMethodAsync(BfvLaunchMethod method)
    {
        if (method == BfvLaunchMethod.Steam && !IsSteamSelectable)
        {
            await Context.Dialogs.ShowMessageAsync(T("选择启动方式"), T("EA/Epic 安装无法通过 Steam 启动。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        if (method == BfvLaunchMethod.Custom)
        {
            var value = BfvLaunchOptions.NormalizeCustomUri(CustomLaunchUri);
            if (value.Length == 0)
            {
                await Context.Dialogs.ShowMessageAsync(T("自定义启动 URI"),
                    T("自定义 URI 无效。请输入包含 :// 的 ASCII URI（不支持 file://）。"), UserMessageKind.Warning).ConfigureAwait(true);
                return;
            }
            Context.Settings.CustomLaunchUri = value;
            CustomLaunchUri = value;
        }
        Context.Settings.LaunchMethod = BfvLaunchOptions.ToSettingValue(method);
        Context.SaveSettings();
        Context.Log.Info($"Launch method selected: {BfvLaunchOptions.GetDisplayName(method)}.");
        RaiseAllPropertiesChanged();
    }

    private async Task SaveCustomUriAsync()
    {
        var value = BfvLaunchOptions.NormalizeCustomUri(CustomLaunchUri);
        if (value.Length == 0)
        {
            await Context.Dialogs.ShowMessageAsync(T("自定义启动 URI"),
                T("自定义 URI 无效。请输入包含 :// 的 ASCII URI（不支持 file://）。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        Context.Settings.CustomLaunchUri = value;
        if (IsCustomSelected)
            Context.Settings.LaunchMethod = BfvLaunchOptions.CustomSettingValue;
        Context.SaveSettings();
        CustomLaunchUri = value;
        RaiseAllPropertiesChanged();
    }

    private async Task OpenSettingsAsync()
    {
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.Settings).ConfigureAwait(true);
    }

    private async Task OpenModsAsync()
    {
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.Mods).ConfigureAwait(true);
    }

    private async Task InstallBotsAsync()
    {
        if (!CanStartGame && !IsWaitingForLaunch)
        {
            await Context.Dialogs.ShowMessageAsync(T("更新人机插件"),
                T("正在启动或连接游戏，请等待当前流程完成后再安装或更新人机插件。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        await Bot.InstallAsync().ConfigureAwait(true);
    }

    private void OnRuntimeChanged(object? sender, EventArgs e)
    {
        RaiseAllPropertiesChanged();
        RaiseCommandStates();
    }

    private void OnAccessChanged(object? sender, RuntimeAccessChangedEventArgs e)
    {
        if (!e.Granted)
            RaiseAllPropertiesChanged();
    }

    private void HandleCommandError(Exception ex)
    {
        Context.Log.Error("Start page command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    protected override void RefreshLocalization()
    {
        Bot.RaiseAllPropertiesChanged();
        Update.RaiseAllPropertiesChanged();
        RaiseCommandStates();
    }

    public override void Dispose()
    {
        Bot.PropertyChanged -= _serviceChangedHandler;
        Update.PropertyChanged -= _serviceChangedHandler;
        Context.Mods.Changed -= _modChangedHandler;
        Context.ModBuilder.Changed -= _modChangedHandler;
        Context.Runtime.StatusChanged -= OnRuntimeChanged;
        Context.Runtime.AccessChanged -= OnAccessChanged;
        Context.Runtime.CleanupSuggestedChanged -= OnRuntimeChanged;
        Bot.Dispose();
        Update.Dispose();
        base.Dispose();
    }
}
