using System.ComponentModel;
using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class SettingsViewModel : LocalizedViewModelBase
{
    private string _bfvPath;
    private string _tongaDllPath;
    private string _botPluginRepositoryUrl;
    private string _botPluginMirrorUrl;
    private string _botPluginBranch;
    private string _launcherUpdateRepositoryUrl;
    private string _launcherUpdateMirrorUrl;
    private string _modCatalogRepositoryUrl;
    private string _modCatalogMirrorUrl;
    private string _modCatalogBranch;
    private bool _autoCheckLauncherUpdates;
    private string _controlHost;
    private double _controlPort;
    private double _rconAuthTimeoutSeconds;
    private string _rconPassword;
    private bool _showRconPassword;
    private string _botRepositoryError = string.Empty;
    private string _botMirrorError = string.Empty;
    private string _botBranchError = string.Empty;
    private string _launcherUpdateRepositoryError = string.Empty;
    private string _launcherUpdateMirrorError = string.Empty;
    private string _modCatalogRepositoryError = string.Empty;
    private string _modCatalogMirrorError = string.Empty;
    private string _modCatalogBranchError = string.Empty;
    private string _dllHashText = string.Empty;
    private string _dllSourceText = string.Empty;
    private string _statusMessage = string.Empty;
    private RuntimeStatusSeverity _statusSeverity;
    private bool _dllExplicit;
    private int _hashVersion;
    private bool _loading;
    private readonly ObservableCollection<string> _botBranchOptions = new();
    private IReadOnlyList<string> _remoteBotBranches = Array.Empty<string>();
    private int _botBranchFetchVersion;
    private CancellationTokenSource? _botBranchFetchCts;
    private bool _updatingBotBranches;
    private bool _fetchingBotBranches;
    private string? _botBranchStatusSource;
    private object?[] _botBranchStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _botBranchStatusSeverity = RuntimeStatusSeverity.Neutral;
    private readonly ObservableCollection<string> _modCatalogBranchOptions = new();
    private IReadOnlyList<string> _remoteModCatalogBranches = Array.Empty<string>();
    private int _modCatalogBranchFetchVersion;
    private CancellationTokenSource? _modCatalogBranchFetchCts;
    private bool _updatingModCatalogBranches;
    private bool _fetchingModCatalogBranches;
    private string? _modCatalogBranchStatusSource;
    private object?[] _modCatalogBranchStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _modCatalogBranchStatusSeverity = RuntimeStatusSeverity.Neutral;

    public SettingsViewModel(LauncherContext context)
        : base(context, PageIds.Settings, "设置与诊断", isFeaturePage: false)
    {
        _bfvPath = context.Settings.BfvPath;
        _tongaDllPath = context.Settings.TongaDllPath;
        _dllExplicit = context.Settings.TongaDllPathExplicit;
        _botPluginRepositoryUrl = context.Settings.BotPluginRepositoryUrl;
        _botPluginMirrorUrl = context.Settings.BotPluginMirrorUrl;
        _botPluginBranch = context.Settings.BotPluginBranch;
        _launcherUpdateRepositoryUrl = context.Settings.LauncherUpdateRepositoryUrl;
        _launcherUpdateMirrorUrl = context.Settings.LauncherUpdateMirrorUrl;
        _modCatalogRepositoryUrl = context.Settings.ModCatalogRepositoryUrl;
        _modCatalogMirrorUrl = context.Settings.ModCatalogMirrorUrl;
        _modCatalogBranch = context.Settings.ModCatalogBranch;
        _autoCheckLauncherUpdates = context.Settings.AutoCheckLauncherUpdates;
        _controlHost = string.IsNullOrWhiteSpace(context.Settings.ControlHost) ? "127.0.0.1" : context.Settings.ControlHost;
        _controlPort = context.Settings.ControlPort;
        _rconAuthTimeoutSeconds = Math.Clamp(context.Settings.RconAuthTimeoutSeconds,
            LauncherSettings.MinRconAuthTimeoutSeconds, LauncherSettings.MaxRconAuthTimeoutSeconds);
        _rconPassword = context.Config.RconPassword;
        _showRconPassword = false;

        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, () => !_loading, HandleCommandError);
        AutoFindBfvCommand = new AsyncRelayCommand(AutoFindBfvAsync, () => !_loading, HandleCommandError);
        BrowseBfvCommand = new AsyncRelayCommand(BrowseBfvAsync, () => !_loading, HandleCommandError);
        UseDefaultDllCommand = new RelayCommand(UseDefaultDll, () => !_loading);
        BrowseDllCommand = new AsyncRelayCommand(BrowseDllAsync, () => !_loading, HandleCommandError);
        RefreshDllHashCommand = new AsyncRelayCommand(RefreshDllHashAsync, () => !_loading, HandleCommandError);
        ApplyRconPasswordCommand = new AsyncRelayCommand(ApplyRconPasswordAsync, () => !_loading, HandleCommandError);
        ReloadConfigCommand = new AsyncRelayCommand(ReloadConfigAsync, () => !_loading, HandleCommandError);
        ImportLegacyCommand = new AsyncRelayCommand(ImportLegacyHostDefaultsAsync, () => !_loading, HandleCommandError);
        CopyDiagnosticsCommand = new AsyncRelayCommand(CopyDiagnosticsAsync, () => !_loading, HandleCommandError);
        OpenDataDirectoryCommand = new AsyncRelayCommand(OpenDataDirectoryAsync, () => !_loading, HandleCommandError);
        OpenLauncherDirectoryCommand = new AsyncRelayCommand(OpenLauncherDirectoryAsync, () => !_loading, HandleCommandError);
        OpenLauncherLogCommand = new AsyncRelayCommand(OpenLauncherLogAsync, () => !_loading, HandleCommandError);
        ShowProtocolHelpCommand = new AsyncRelayCommand(ShowProtocolHelpAsync, () => !_loading, HandleCommandError);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => Context.IsRconAuthenticated && !_loading, HandleCommandError);
        ResetBotRepositoryCommand = new RelayCommand(() => BotPluginRepositoryUrl = BotPluginRepository.DefaultUrl,
            () => !_loading);
        ResetBotMirrorCommand = new RelayCommand(() => BotPluginMirrorUrl = BotPluginRepository.DefaultCnbMirrorUrl,
            () => !_loading);
        ResetBotBranchCommand = new RelayCommand(() => BotPluginBranch = BotPluginBranchPolicy.DefaultBranch,
            () => !_loading);
        ResetLauncherUpdateRepositoryCommand = new RelayCommand(() =>
            LauncherUpdateRepositoryUrl = LauncherUpdateRepository.DefaultUrl, () => !_loading);
        ResetLauncherUpdateMirrorCommand = new RelayCommand(() =>
            LauncherUpdateMirrorUrl = LauncherUpdateRepository.DefaultCnbMirrorUrl, () => !_loading);
        RefreshBotBranchesCommand = new AsyncRelayCommand(RefreshBotBranchesAsync,
            () => !_loading && !_fetchingBotBranches, HandleCommandError);
        UpdateBotBranchOptions(_remoteBotBranches, _botPluginBranch);
        ResetModCatalogRepositoryCommand = new RelayCommand(
            () => ModCatalogRepositoryUrl = ModCatalogRepository.DefaultGitHubUrl, () => !_loading);
        ResetModCatalogMirrorCommand = new RelayCommand(
            () => ModCatalogMirrorUrl = ModCatalogRepository.DefaultCnbUrl, () => !_loading);
        ResetModCatalogBranchCommand = new RelayCommand(
            () => ModCatalogBranch = ModCatalogBranchPolicy.DefaultBranch, () => !_loading);
        RefreshModCatalogBranchesCommand = new AsyncRelayCommand(RefreshModCatalogBranchesAsync,
            () => !_loading && !_fetchingModCatalogBranches, HandleCommandError);
        UpdateModCatalogBranchOptions(_remoteModCatalogBranches, _modCatalogBranch);

        Context.Runtime.AccessChanged += OnAccessChanged;
        Context.Runtime.StatusChanged += OnRuntimeStatusChanged;
        _ = RefreshDllHashAsync();
    }

    public AsyncRelayCommand SaveSettingsCommand { get; }
    public AsyncRelayCommand AutoFindBfvCommand { get; }
    public AsyncRelayCommand BrowseBfvCommand { get; }
    public RelayCommand UseDefaultDllCommand { get; }
    public AsyncRelayCommand BrowseDllCommand { get; }
    public AsyncRelayCommand RefreshDllHashCommand { get; }
    public AsyncRelayCommand ApplyRconPasswordCommand { get; }
    public AsyncRelayCommand ReloadConfigCommand { get; }
    public AsyncRelayCommand ImportLegacyCommand { get; }
    public AsyncRelayCommand CopyDiagnosticsCommand { get; }
    public AsyncRelayCommand OpenDataDirectoryCommand { get; }
    public AsyncRelayCommand OpenLauncherDirectoryCommand { get; }
    public AsyncRelayCommand OpenLauncherLogCommand { get; }
    public AsyncRelayCommand ShowProtocolHelpCommand { get; }
    public AsyncRelayCommand DisconnectCommand { get; }
    public RelayCommand ResetBotRepositoryCommand { get; }
    public RelayCommand ResetBotMirrorCommand { get; }
    public RelayCommand ResetBotBranchCommand { get; }
    public AsyncRelayCommand RefreshBotBranchesCommand { get; }
    public RelayCommand ResetLauncherUpdateRepositoryCommand { get; }
    public RelayCommand ResetLauncherUpdateMirrorCommand { get; }
    public RelayCommand ResetModCatalogRepositoryCommand { get; }
    public RelayCommand ResetModCatalogMirrorCommand { get; }
    public RelayCommand ResetModCatalogBranchCommand { get; }
    public AsyncRelayCommand RefreshModCatalogBranchesCommand { get; }

    // Wired by the shell to the bot/update services.
    public Func<bool>? IsBotOperationRunning { get; set; }
    public Func<bool>? IsLauncherUpdateOperationRunning { get; set; }
    public Func<Task>? OnBotRepositoryChangedAsync { get; set; }
    public Func<Task>? OnLauncherUpdateRepositoryChangedAsync { get; set; }
    public Func<Task>? OnAutoCheckEnabledAsync { get; set; }
    public Func<Task>? OnBotLocalRefreshAsync { get; set; }
    public Func<string, string, CancellationToken, Task<BotPluginBranchList>>? FetchBotBranchesAsync { get; set; }
    public Func<string, string, CancellationToken, Task<ModCatalogBranchList>>? FetchModCatalogBranchesAsync { get; set; }

    public string BfvPath
    {
        get => _bfvPath;
        set
        {
            if (SetProperty(ref _bfvPath, value ?? string.Empty))
                NotifyUnsavedSettingsChanged();
        }
    }

    public string TongaDllPath
    {
        get => _tongaDllPath;
        set
        {
            if (SetProperty(ref _tongaDllPath, value ?? string.Empty))
                NotifyUnsavedSettingsChanged();
        }
    }

    public string BotPluginRepositoryUrl
    {
        get => _botPluginRepositoryUrl;
        set
        {
            if (SetProperty(ref _botPluginRepositoryUrl, value ?? string.Empty))
            {
                BotRepositoryError = string.Empty;
                InvalidateRemoteBotBranches();
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string BotPluginBranch
    {
        get => _botPluginBranch;
        set
        {
            var next = value ?? string.Empty;
            if (_updatingBotBranches)
            {
                if (SetProperty(ref _botPluginBranch, next))
                    NotifyUnsavedSettingsChanged();
                return;
            }
            if (SetProperty(ref _botPluginBranch, next))
            {
                BotBranchError = string.Empty;
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public ObservableCollection<string> BotBranchOptions => _botBranchOptions;

    public string LauncherUpdateRepositoryUrl
    {
        get => _launcherUpdateRepositoryUrl;
        set
        {
            if (SetProperty(ref _launcherUpdateRepositoryUrl, value ?? string.Empty))
            {
                LauncherUpdateRepositoryError = string.Empty;
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string LauncherUpdateMirrorUrl
    {
        get => _launcherUpdateMirrorUrl;
        set
        {
            if (SetProperty(ref _launcherUpdateMirrorUrl, value ?? string.Empty))
            {
                LauncherUpdateMirrorError = string.Empty;
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string BotPluginMirrorUrl
    {
        get => _botPluginMirrorUrl;
        set
        {
            if (SetProperty(ref _botPluginMirrorUrl, value ?? string.Empty))
            {
                BotMirrorError = string.Empty;
                InvalidateRemoteBotBranches();
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string ModCatalogRepositoryUrl
    {
        get => _modCatalogRepositoryUrl;
        set
        {
            if (SetProperty(ref _modCatalogRepositoryUrl, value ?? string.Empty))
            {
                ModCatalogRepositoryError = string.Empty;
                InvalidateRemoteModCatalogBranches();
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string ModCatalogMirrorUrl
    {
        get => _modCatalogMirrorUrl;
        set
        {
            if (SetProperty(ref _modCatalogMirrorUrl, value ?? string.Empty))
            {
                ModCatalogMirrorError = string.Empty;
                InvalidateRemoteModCatalogBranches();
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public string ModCatalogBranch
    {
        get => _modCatalogBranch;
        set
        {
            var next = value ?? string.Empty;
            if (_updatingModCatalogBranches)
            {
                if (SetProperty(ref _modCatalogBranch, next))
                    NotifyUnsavedSettingsChanged();
                return;
            }
            if (SetProperty(ref _modCatalogBranch, next))
            {
                ModCatalogBranchError = string.Empty;
                NotifyUnsavedSettingsChanged();
            }
        }
    }

    public ObservableCollection<string> ModCatalogBranchOptions => _modCatalogBranchOptions;

    public bool AutoCheckLauncherUpdates
    {
        get => _autoCheckLauncherUpdates;
        set
        {
            if (SetProperty(ref _autoCheckLauncherUpdates, value))
                NotifyUnsavedSettingsChanged();
        }
    }

    public string ControlHost
    {
        get => _controlHost;
        set
        {
            if (SetProperty(ref _controlHost, value ?? string.Empty))
                NotifyUnsavedSettingsChanged();
        }
    }

    public double ControlPort
    {
        get => _controlPort;
        set
        {
            var next = double.IsNaN(value) ? 0 : Math.Clamp(Math.Round(value), 0, 65535);
            if (SetProperty(ref _controlPort, next))
                NotifyUnsavedSettingsChanged();
        }
    }

    public double RconAuthTimeoutSeconds
    {
        get => _rconAuthTimeoutSeconds;
        set
        {
            var next = double.IsNaN(value) ? 10 : Math.Clamp(Math.Round(value),
                LauncherSettings.MinRconAuthTimeoutSeconds, LauncherSettings.MaxRconAuthTimeoutSeconds);
            if (SetProperty(ref _rconAuthTimeoutSeconds, next))
                NotifyUnsavedSettingsChanged();
        }
    }

    public string RconPassword
    {
        get => _rconPassword;
        set => SetProperty(ref _rconPassword, value ?? string.Empty);
    }

    public bool ShowRconPassword
    {
        get => _showRconPassword;
        set => SetProperty(ref _showRconPassword, value);
    }

    public string BotRepositoryError
    {
        get => _botRepositoryError;
        private set
        {
            if (SetProperty(ref _botRepositoryError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasBotRepositoryError));
        }
    }

    public bool HasBotRepositoryError => !string.IsNullOrEmpty(_botRepositoryError);

    public string BotBranchError
    {
        get => _botBranchError;
        private set
        {
            if (SetProperty(ref _botBranchError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasBotBranchError));
        }
    }

    public bool HasBotBranchError => !string.IsNullOrEmpty(_botBranchError);

    public string BotMirrorError
    {
        get => _botMirrorError;
        private set
        {
            if (SetProperty(ref _botMirrorError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasBotMirrorError));
        }
    }

    public bool HasBotMirrorError => !string.IsNullOrEmpty(_botMirrorError);

    public string LauncherUpdateRepositoryError
    {
        get => _launcherUpdateRepositoryError;
        private set
        {
            if (SetProperty(ref _launcherUpdateRepositoryError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasLauncherUpdateRepositoryError));
        }
    }

    public bool HasLauncherUpdateRepositoryError => !string.IsNullOrEmpty(_launcherUpdateRepositoryError);

    public string LauncherUpdateMirrorError
    {
        get => _launcherUpdateMirrorError;
        private set
        {
            if (SetProperty(ref _launcherUpdateMirrorError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasLauncherUpdateMirrorError));
        }
    }

    public bool HasLauncherUpdateMirrorError => !string.IsNullOrEmpty(_launcherUpdateMirrorError);

    public string ModCatalogRepositoryError
    {
        get => _modCatalogRepositoryError;
        private set
        {
            if (SetProperty(ref _modCatalogRepositoryError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasModCatalogRepositoryError));
        }
    }

    public bool HasModCatalogRepositoryError => !string.IsNullOrEmpty(_modCatalogRepositoryError);

    public string ModCatalogMirrorError
    {
        get => _modCatalogMirrorError;
        private set
        {
            if (SetProperty(ref _modCatalogMirrorError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasModCatalogMirrorError));
        }
    }

    public bool HasModCatalogMirrorError => !string.IsNullOrEmpty(_modCatalogMirrorError);

    public string ModCatalogBranchError
    {
        get => _modCatalogBranchError;
        private set
        {
            if (SetProperty(ref _modCatalogBranchError, value ?? string.Empty))
                OnPropertyChanged(nameof(HasModCatalogBranchError));
        }
    }

    public bool HasModCatalogBranchError => !string.IsNullOrEmpty(_modCatalogBranchError);

    public string DllHashText
    {
        get => _dllHashText;
        private set => SetProperty(ref _dllHashText, value ?? string.Empty);
    }

    public string DllSourceText
    {
        get => _dllSourceText;
        private set => SetProperty(ref _dllSourceText, value ?? string.Empty);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value ?? string.Empty))
                OnPropertyChanged(nameof(HasStatusMessage));
        }
    }

    public bool HasStatusMessage => !string.IsNullOrEmpty(_statusMessage);
    public int UnsavedSettingsCount => CountUnsavedSettings();
    public bool HasUnsavedSettings => UnsavedSettingsCount > 0;
    public string UnsavedSettingsText
    {
        get
        {
            var count = UnsavedSettingsCount;
            return count > 0 ? F("有 {0} 项未保存修改，点击“保存修改”后生效。", count) : string.Empty;
        }
    }
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool CanDisconnect => Context.IsRconAuthenticated;
    public string ConfigPath => Context.Paths.ConfigPath;
    public string LauncherSettingsPath => Context.Paths.LauncherSettingsPath;
    public string LauncherLogPath => Context.Paths.LauncherLogPath;
    public string RoomProfilePath => Context.Paths.RoomProfilePath;
    public string ServerSettingsProfilePath => Context.Paths.ServerSettingsProfilePath;
    public string DataDirectory => Context.Paths.LauncherDataDirectory;
    public string SelectedDllSource => DescribeDllSource(ResolveDisplayedDllPath());
    public string PageSubtitle => T("配置启动器行为、游戏路径、连接参数与诊断信息。");
    public string SectionLaunchUpdate => T("启动器更新");
    public string UpdateRepositoryLabel => T("更新仓库");
    public string CnbMirrorLabel => T("CNB 镜像仓库");
    public string RestoreDefaultLabel => T("恢复默认");
    public string UpdateRepositoryHint => T("优先访问 GitHub 正式 Release；GitHub 不可访问时再尝试 CNB 镜像。更新包含可执行文件，请只使用可信仓库。");
    public string MirrorHint => T("GitHub 不可访问时启用；留空可禁用回退。");
    public string AutoCheckLabel => T("启动时自动检查更新");
    public string ForcedOfflineHint => T("启动游戏后强制自动离线，不提供关闭选项；禁止使用启动器进入官方服务器。所选 Tonga.dll 必须支持强制离线握手，否则启动器会拒绝启动或连接。");
    public string SectionEnvironment => T("环境与连接");
    public string BfvPathLabel => T("bfv.exe 路径");
    public string AutoFindLabel => T("自动查找");
    public string BrowseLabel => T("浏览...");
    public string DllPathLabel => T("Tonga.dll 路径");
    public string UseDefaultLabel => T("使用默认版本");
    public string BotRepositoryLabel => T("人机仓库");
    public string BotRepositoryHint => T("仅支持 GitHub 或 CNB 上的 Tonga-Bots 仓库；主仓库为 GitHub 时，不可访问才尝试 CNB 镜像。");
    public bool ShowBotBranch => BotPluginBranchPolicy.AllowSelection;
    public string BotBranchLabel => T("人机分支");
    public string BotBranchHint => T("默认 main；从配置的人机仓库同步远端分支，GitHub 不可访问时自动使用 CNB 镜像；保存后按新分支重新检查更新。");
    public string RefreshBotBranchesLabel => T("刷新分支");
    public string BotBranchStatus => _botBranchStatusSource is null
        ? string.Empty
        : _botBranchStatusArgs.Length == 0
            ? T(_botBranchStatusSource)
            : F(_botBranchStatusSource, _botBranchStatusArgs);
    public bool HasBotBranchStatus => !string.IsNullOrEmpty(BotBranchStatus);
    public RuntimeStatusSeverity BotBranchStatusSeverity => _botBranchStatusSeverity;
    public string SectionModCatalog => T("模组库");
    public string ModCatalogRepositoryLabel => T("模组库 GitHub 仓库");
    public string ModCatalogMirrorLabel => T("模组库 CNB 镜像仓库");
    public string ModCatalogBranchLabel => T("模组库分支");
    public string ModCatalogRepositoryHint => T("仅支持 GitHub 上的模组库仓库；目录固定读取仓库内的 catalog/index.json。");
    public string ModCatalogMirrorHint => T("GitHub 不可访问时启用；仅支持 CNB 模组库仓库，留空可禁用回退。");
    public string ModCatalogBranchHint => T("默认 main；从配置的模组库同步远端分支，GitHub 不可访问时自动使用 CNB 镜像；保存后刷新目录生效。");
    public string RefreshModCatalogBranchesLabel => T("刷新分支");
    public string ModCatalogBranchStatus => _modCatalogBranchStatusSource is null
        ? string.Empty
        : _modCatalogBranchStatusArgs.Length == 0
            ? T(_modCatalogBranchStatusSource)
            : F(_modCatalogBranchStatusSource, _modCatalogBranchStatusArgs);
    public bool HasModCatalogBranchStatus => !string.IsNullOrEmpty(ModCatalogBranchStatus);
    public RuntimeStatusSeverity ModCatalogBranchStatusSeverity => _modCatalogBranchStatusSeverity;
    public string ControlHostLabel => T("控制主机");
    public string ControlPortLabel => T("端口（0=自动）");
    public string RconTimeoutLabel => T("RCON 认证超时（秒）");
    public string RconPasswordLabel => T("RCON 密码");
    public string ShowPasswordLabel => T("显示密码");
    public string ApplyRconPasswordLabel => T("保存 RCON 密码");
    public string ConfigPathLabel => T("TONGA 配置");
    public string LauncherSettingsPathLabel => T("启动器设置");
    public string LauncherLogPathLabel => T("启动器日志");
    public string RoomProfilePathLabel => T("房间默认值");
    public string ServerSettingsProfilePathLabel => T("服务器规则");
    public string SectionOperations => T("操作");
    public string DisconnectLabel => T("断开 RCON");
    public string ImportLegacyLabel => T("导入 Tonga.cfg 主机默认值");
    public string ReloadConfigLabel => T("重新加载 Tonga.cfg");
    public string SaveSettingsLabel => T("保存启动器设置");
    public string SaveChangesLabel => T("保存修改");
    public string CopyDiagnosticsLabel => T("复制诊断信息");
    public string OpenDataLabel => T("打开 TONGA 数据目录");
    public string OpenLauncherDirectoryLabel => T("打开启动器目录");
    public string OpenLogLabel => T("打开启动器日志");
    public string ProtocolHelpLabel => T("协议与边界说明...");

    public void ReloadFromContext()
    {
        _loading = true;
        try
        {
            BfvPath = Context.Settings.BfvPath;
            TongaDllPath = Context.Settings.TongaDllPath;
            _dllExplicit = Context.Settings.TongaDllPathExplicit;
            BotPluginRepositoryUrl = Context.Settings.BotPluginRepositoryUrl;
            BotPluginMirrorUrl = Context.Settings.BotPluginMirrorUrl;
            BotPluginBranch = Context.Settings.BotPluginBranch;
            UpdateBotBranchOptions(_remoteBotBranches, BotPluginBranch);
            LauncherUpdateRepositoryUrl = Context.Settings.LauncherUpdateRepositoryUrl;
            LauncherUpdateMirrorUrl = Context.Settings.LauncherUpdateMirrorUrl;
            ModCatalogRepositoryUrl = Context.Settings.ModCatalogRepositoryUrl;
            ModCatalogMirrorUrl = Context.Settings.ModCatalogMirrorUrl;
            ModCatalogBranch = Context.Settings.ModCatalogBranch;
            UpdateModCatalogBranchOptions(_remoteModCatalogBranches, ModCatalogBranch);
            AutoCheckLauncherUpdates = Context.Settings.AutoCheckLauncherUpdates;
            ControlHost = string.IsNullOrWhiteSpace(Context.Settings.ControlHost) ? "127.0.0.1" : Context.Settings.ControlHost;
            ControlPort = Context.Settings.ControlPort;
            RconAuthTimeoutSeconds = Context.Settings.RconAuthTimeoutSeconds;
            RconPassword = Context.Config.RconPassword;
        }
        finally
        {
            _loading = false;
        }
        _ = RefreshDllHashAsync();
        NotifyUnsavedSettingsChanged();
    }

    public override void OnActivated()
    {
        base.OnActivated();
        if (FetchModCatalogBranchesAsync is not null)
            _ = RefreshModCatalogBranchesAsync();
        if (!ShowBotBranch || FetchBotBranchesAsync is null)
            return;
        _ = RefreshBotBranchesAsync();
    }

    private bool TryValidateBotSourceFields(out BotPluginRepository repository, out BotPluginRepository? mirror)
    {
        repository = BotPluginRepository.Default;
        mirror = null;
        if (!BotPluginRepository.TryParse(BotPluginRepositoryUrl, out var parsed) || parsed is null)
        {
            BotRepositoryError = T("请输入有效的 GitHub 或 CNB 仓库地址");
            return false;
        }
        repository = parsed;
        mirror = BotPluginRepository.ResolveMirror(BotPluginMirrorUrl);
        if (!string.IsNullOrWhiteSpace(BotPluginMirrorUrl) && mirror is null)
        {
            BotMirrorError = T("请输入有效的 CNB 镜像仓库地址，或将镜像留空");
            return false;
        }
        if (repository.IsCnb && mirror is not null)
        {
            BotMirrorError = T("主仓库已使用 CNB，请将镜像留空。");
            return false;
        }
        if (!repository.IsOfficial && mirror?.IsOfficialCnbMirror == true)
        {
            BotMirrorError = T("自定义主仓库需要填写对应的 CNB 镜像，或将镜像留空");
            return false;
        }
        return true;
    }

    private bool TryValidateModCatalogSourceFields(
        out ModCatalogRepository repository,
        out ModCatalogRepository? mirror)
    {
        repository = ModCatalogRepository.Default;
        mirror = null;
        if (!ModCatalogRepository.TryParse(ModCatalogRepositoryUrl, out var parsed) || parsed is null)
        {
            ModCatalogRepositoryError = T("请输入有效的 GitHub 模组库仓库地址");
            return false;
        }
        repository = parsed;
        mirror = ModCatalogRepository.ResolveMirror(ModCatalogMirrorUrl);
        if (!string.IsNullOrWhiteSpace(ModCatalogMirrorUrl) && mirror is null)
        {
            ModCatalogMirrorError = T("请输入有效的 CNB 模组库镜像仓库地址，或将镜像留空");
            return false;
        }
        if (!repository.IsOfficial && mirror?.IsOfficialCnbMirror == true)
        {
            ModCatalogMirrorError = T("自定义模组库需要填写对应的 CNB 镜像，或将镜像留空");
            return false;
        }
        return true;
    }

    private static bool TextEquals(string? left, string? right) =>
        string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Counts form values that differ from the launcher settings applied by
    /// the save command. The RCON password is saved separately and excluded.
    /// </summary>
    private int CountUnsavedSettings()
    {
        var saved = Context.Settings;
        var count = 0;

        if (!TextEquals(BfvPath, saved.BfvPath))
            count++;
        if (_dllExplicit != saved.TongaDllPathExplicit || !TextEquals(TongaDllPath, saved.TongaDllPath))
            count++;

        var savedBotRepository = BotPluginRepository.Resolve(saved.BotPluginRepositoryUrl).Url;
        var botRepository = BotPluginRepository.TryParse(BotPluginRepositoryUrl, out var parsedBotRepository)
            ? parsedBotRepository!.Url
            : BotPluginRepositoryUrl.Trim();
        if (!string.Equals(botRepository, savedBotRepository, StringComparison.OrdinalIgnoreCase))
            count++;

        var savedBotMirror = BotPluginRepository.ResolveMirror(saved.BotPluginMirrorUrl)?.Url ?? string.Empty;
        var botMirror = string.IsNullOrWhiteSpace(BotPluginMirrorUrl)
            ? string.Empty
            : BotPluginRepository.TryParseMirror(BotPluginMirrorUrl, out var parsedBotMirror)
                ? parsedBotMirror!.Url
                : BotPluginMirrorUrl.Trim();
        if (!string.Equals(botMirror, savedBotMirror, StringComparison.OrdinalIgnoreCase))
            count++;

        if (ShowBotBranch)
        {
            var savedBranch = BotPluginBranchPolicy.Resolve(saved.BotPluginBranch);
            var branch = BotPluginBranch.Trim();
            if (BotPluginBranchPolicy.TryParse(branch, out var parsedBranch))
                branch = parsedBranch!;
            if (!string.Equals(branch, savedBranch, StringComparison.Ordinal))
                count++;
        }

        var savedCatalogRepository = ModCatalogRepository.Resolve(saved.ModCatalogRepositoryUrl).Url;
        var catalogRepository = ModCatalogRepository.TryParse(ModCatalogRepositoryUrl, out var parsedCatalogRepository)
            ? parsedCatalogRepository!.Url
            : ModCatalogRepositoryUrl.Trim();
        if (!string.Equals(catalogRepository, savedCatalogRepository, StringComparison.OrdinalIgnoreCase))
            count++;

        var savedCatalogMirror = ModCatalogRepository.ResolveMirror(saved.ModCatalogMirrorUrl)?.Url ?? string.Empty;
        var catalogMirror = string.IsNullOrWhiteSpace(ModCatalogMirrorUrl)
            ? string.Empty
            : ModCatalogRepository.TryParseMirror(ModCatalogMirrorUrl, out var parsedCatalogMirror)
                ? parsedCatalogMirror!.Url
                : ModCatalogMirrorUrl.Trim();
        if (!string.Equals(catalogMirror, savedCatalogMirror, StringComparison.OrdinalIgnoreCase))
            count++;

        var savedCatalogBranch = ModCatalogBranchPolicy.Resolve(saved.ModCatalogBranch);
        var catalogBranch = ModCatalogBranch.Trim();
        if (ModCatalogBranchPolicy.TryParse(catalogBranch, out var parsedCatalogBranch))
            catalogBranch = parsedCatalogBranch!;
        if (!string.Equals(catalogBranch, savedCatalogBranch, StringComparison.Ordinal))
            count++;

        var savedUpdateRepository = LauncherUpdateRepository.Resolve(saved.LauncherUpdateRepositoryUrl).Url;
        var updateRepository = LauncherUpdateRepository.TryParse(LauncherUpdateRepositoryUrl, out var parsedUpdate)
            ? parsedUpdate!.Url
            : LauncherUpdateRepositoryUrl.Trim();
        if (!string.Equals(updateRepository, savedUpdateRepository, StringComparison.OrdinalIgnoreCase))
            count++;

        var savedUpdateMirror = LauncherUpdateRepository.ResolveMirror(saved.LauncherUpdateMirrorUrl)?.Url ?? string.Empty;
        var updateMirror = string.IsNullOrWhiteSpace(LauncherUpdateMirrorUrl)
            ? string.Empty
            : LauncherUpdateRepository.TryParseMirror(LauncherUpdateMirrorUrl, out var parsedUpdateMirror)
                ? parsedUpdateMirror!.Url
                : LauncherUpdateMirrorUrl.Trim();
        if (!string.Equals(updateMirror, savedUpdateMirror, StringComparison.OrdinalIgnoreCase))
            count++;

        if (AutoCheckLauncherUpdates != saved.AutoCheckLauncherUpdates)
            count++;

        var savedHost = string.IsNullOrWhiteSpace(saved.ControlHost) ? "127.0.0.1" : saved.ControlHost.Trim();
        var host = string.IsNullOrWhiteSpace(ControlHost) ? "127.0.0.1" : ControlHost.Trim();
        if (!string.Equals(host, savedHost, StringComparison.OrdinalIgnoreCase))
            count++;

        if ((int)Math.Round(ControlPort) != saved.ControlPort)
            count++;
        if ((int)Math.Round(RconAuthTimeoutSeconds) != Math.Clamp(saved.RconAuthTimeoutSeconds,
                LauncherSettings.MinRconAuthTimeoutSeconds, LauncherSettings.MaxRconAuthTimeoutSeconds))
            count++;

        return count;
    }

    private void NotifyUnsavedSettingsChanged()
    {
        OnPropertyChanged(nameof(UnsavedSettingsCount));
        OnPropertyChanged(nameof(HasUnsavedSettings));
        OnPropertyChanged(nameof(UnsavedSettingsText));
    }

    private void InvalidateRemoteBotBranches()
    {
        if (_updatingBotBranches)
            return;
        _remoteBotBranches = Array.Empty<string>();
        UpdateBotBranchOptions(_remoteBotBranches, BotPluginBranch);
        SetBotBranchStatus(null, null, RuntimeStatusSeverity.Neutral);
    }

    private void UpdateBotBranchOptions(IReadOnlyList<string> remoteBranches, string? selected)
    {
        var desired = new List<string> { BotPluginBranchPolicy.DefaultBranch };
        var current = selected?.Trim();
        var currentValid = !string.IsNullOrEmpty(current) &&
                           BotPluginBranchPolicy.TryParse(current, out var normalizedCurrent)
            ? normalizedCurrent
            : null;
        if (!string.IsNullOrEmpty(currentValid) &&
            !string.Equals(currentValid, BotPluginBranchPolicy.DefaultBranch, StringComparison.Ordinal))
            desired.Add(currentValid);
        foreach (var branch in remoteBranches)
        {
            if (BotPluginBranchPolicy.TryParse(branch, out var normalized) &&
                !desired.Contains(normalized!, StringComparer.Ordinal))
                desired.Add(normalized!);
        }
        _updatingBotBranches = true;
        try
        {
            _botBranchOptions.Clear();
            foreach (var branch in desired)
                _botBranchOptions.Add(branch);
            BotPluginBranch = desired.Contains(current ?? string.Empty, StringComparer.Ordinal)
                ? current!
                : desired[0];
        }
        finally
        {
            _updatingBotBranches = false;
        }
    }

    private void SetBotBranchStatus(string? source, object?[]? args, RuntimeStatusSeverity severity)
    {
        _botBranchStatusSource = source;
        _botBranchStatusArgs = args ?? Array.Empty<object?>();
        _botBranchStatusSeverity = severity;
        OnPropertyChanged(nameof(BotBranchStatus));
        OnPropertyChanged(nameof(HasBotBranchStatus));
        OnPropertyChanged(nameof(BotBranchStatusSeverity));
    }

    private async Task RefreshBotBranchesAsync()
    {
        if (!ShowBotBranch || FetchBotBranchesAsync is null)
            return;
        if (!TryValidateBotSourceFields(out var repository, out var mirror))
            return;
        var fetch = FetchBotBranchesAsync;
        var version = Interlocked.Increment(ref _botBranchFetchVersion);
        _botBranchFetchCts?.Cancel();
        _botBranchFetchCts?.Dispose();
        _botBranchFetchCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        _fetchingBotBranches = true;
        RefreshBotBranchesCommand.RaiseCanExecuteChanged();
        SetBotBranchStatus("正在获取远端分支…", null, RuntimeStatusSeverity.Neutral);
        try
        {
            var result = await fetch(repository.Url, mirror?.Url ?? string.Empty, _botBranchFetchCts.Token)
                .ConfigureAwait(true);
            if (version != _botBranchFetchVersion)
                return;
            _remoteBotBranches = result.Branches.ToArray();
            UpdateBotBranchOptions(_remoteBotBranches, BotPluginBranch);
            var source = result.UsedMirror ? T("CNB 镜像") : result.Source;
            SetBotBranchStatus("已同步 {0} 个分支（{1}）",
                new object?[] { result.Branches.Count, source }, RuntimeStatusSeverity.Success);
        }
        catch (OperationCanceledException)
        {
            if (version == _botBranchFetchVersion)
                SetBotBranchStatus(null, null, RuntimeStatusSeverity.Neutral);
        }
        catch (Exception ex)
        {
            if (version != _botBranchFetchVersion)
                return;
            Context.Log.Warn("Bot plugin branch refresh failed: " + ex.Message);
            SetBotBranchStatus("获取远端分支失败，已保留现有列表", null, RuntimeStatusSeverity.Warning);
        }
        finally
        {
            if (version == _botBranchFetchVersion)
            {
                _fetchingBotBranches = false;
                RefreshBotBranchesCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private void InvalidateRemoteModCatalogBranches()
    {
        if (_updatingModCatalogBranches)
            return;
        _remoteModCatalogBranches = Array.Empty<string>();
        UpdateModCatalogBranchOptions(_remoteModCatalogBranches, ModCatalogBranch);
        SetModCatalogBranchStatus(null, null, RuntimeStatusSeverity.Neutral);
    }

    private void UpdateModCatalogBranchOptions(IReadOnlyList<string> remoteBranches, string? selected)
    {
        var desired = new List<string> { ModCatalogBranchPolicy.DefaultBranch };
        var current = selected?.Trim();
        var currentValid = !string.IsNullOrEmpty(current) &&
                           ModCatalogBranchPolicy.TryParse(current, out var normalizedCurrent)
            ? normalizedCurrent
            : null;
        if (!string.IsNullOrEmpty(currentValid) &&
            !string.Equals(currentValid, ModCatalogBranchPolicy.DefaultBranch, StringComparison.Ordinal))
            desired.Add(currentValid);
        foreach (var branch in remoteBranches)
        {
            if (ModCatalogBranchPolicy.TryParse(branch, out var normalized) &&
                !desired.Contains(normalized!, StringComparer.Ordinal))
                desired.Add(normalized!);
        }
        _updatingModCatalogBranches = true;
        try
        {
            _modCatalogBranchOptions.Clear();
            foreach (var branch in desired)
                _modCatalogBranchOptions.Add(branch);
            ModCatalogBranch = desired.Contains(current ?? string.Empty, StringComparer.Ordinal)
                ? current!
                : desired[0];
        }
        finally
        {
            _updatingModCatalogBranches = false;
        }
    }

    private void SetModCatalogBranchStatus(
        string? source,
        object?[]? args,
        RuntimeStatusSeverity severity)
    {
        _modCatalogBranchStatusSource = source;
        _modCatalogBranchStatusArgs = args ?? Array.Empty<object?>();
        _modCatalogBranchStatusSeverity = severity;
        OnPropertyChanged(nameof(ModCatalogBranchStatus));
        OnPropertyChanged(nameof(HasModCatalogBranchStatus));
        OnPropertyChanged(nameof(ModCatalogBranchStatusSeverity));
    }

    private async Task RefreshModCatalogBranchesAsync()
    {
        var fetch = FetchModCatalogBranchesAsync;
        if (fetch is null)
            return;
        if (!TryValidateModCatalogSourceFields(out var repository, out var mirror))
            return;
        var version = Interlocked.Increment(ref _modCatalogBranchFetchVersion);
        _modCatalogBranchFetchCts?.Cancel();
        _modCatalogBranchFetchCts?.Dispose();
        _modCatalogBranchFetchCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        _fetchingModCatalogBranches = true;
        RefreshModCatalogBranchesCommand.RaiseCanExecuteChanged();
        SetModCatalogBranchStatus("正在获取远端分支…", null, RuntimeStatusSeverity.Neutral);
        try
        {
            var result = await fetch(repository.Url, mirror?.Url ?? string.Empty,
                _modCatalogBranchFetchCts.Token).ConfigureAwait(true);
            if (version != _modCatalogBranchFetchVersion)
                return;
            _remoteModCatalogBranches = result.Branches.ToArray();
            UpdateModCatalogBranchOptions(_remoteModCatalogBranches, ModCatalogBranch);
            var source = result.UsedMirror ? T("CNB 镜像") : result.Source;
            SetModCatalogBranchStatus("已同步 {0} 个分支（{1}）",
                new object?[] { result.Branches.Count, source }, RuntimeStatusSeverity.Success);
        }
        catch (OperationCanceledException)
        {
            if (version == _modCatalogBranchFetchVersion)
                SetModCatalogBranchStatus(null, null, RuntimeStatusSeverity.Neutral);
        }
        catch (Exception ex)
        {
            if (version != _modCatalogBranchFetchVersion)
                return;
            Context.Log.Warn("MOD catalog branch refresh failed: " + ex.Message);
            SetModCatalogBranchStatus("获取远端分支失败，已保留现有列表", null,
                RuntimeStatusSeverity.Warning);
        }
        finally
        {
            if (version == _modCatalogBranchFetchVersion)
            {
                _fetchingModCatalogBranches = false;
                RefreshModCatalogBranchesCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private void OnAccessChanged(object? sender, RuntimeAccessChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CanDisconnect));
        DisconnectCommand.RaiseCanExecuteChanged();
    }

    private void OnRuntimeStatusChanged(object? sender, EventArgs e) =>
        OnPropertyChanged(nameof(CanDisconnect));

    private async Task RefreshDllHashAsync()
    {
        var version = Interlocked.Increment(ref _hashVersion);
        var path = ResolveDisplayedDllPath();
        DllSourceText = DescribeDllSource(path);
        if (string.IsNullOrWhiteSpace(path))
        {
            DllHashText = T("文件不存在");
            return;
        }
        try
        {
            var hash = await Task.Run(() => ComputeSha256(path)).ConfigureAwait(true);
            if (version != _hashVersion)
                return;
            DllHashText = hash is null ? T("文件不存在") : "SHA-256: " + hash;
        }
        catch (Exception ex)
        {
            if (version != _hashVersion)
                return;
            DllHashText = F("无法读取文件 ({0})", ex.Message);
        }
    }

    private string ResolveDisplayedDllPath()
    {
        var trimmed = TongaDllPath.Trim();
        var resolved = Context.Paths.FindConfiguredRuntimeDll(trimmed, _dllExplicit);
        return resolved ?? (trimmed.Length > 0 ? trimmed : string.Empty);
    }

    private string DescribeDllSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        if (SamePath(path, Context.Paths.LauncherRuntimeDllPath))
            return T("来源: 启动器目录");
        if (SamePath(path, Context.Paths.InstalledRuntimeDllPath))
            return T("来源: TONGA 数据目录");
        return T("来源: 自定义路径");
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static string? ComputeSha256(string path)
    {
        if (!File.Exists(path))
            return null;
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private async Task AutoFindBfvAsync()
    {
        try
        {
            var found = await Task.Run(() => BfvLocator.FindInstalled()).ConfigureAwait(true);
            if (found is null)
            {
                await Context.Dialogs.ShowMessageAsync(T("自动查找 BFV"), T("未找到 BFV 安装目录。"), UserMessageKind.Information).ConfigureAwait(true);
                return;
            }
            Context.Settings.BfvPath = found;
            BfvPath = found;
            NotifyUnsavedSettingsChanged();
            Context.Log.Info("BFV path found automatically: " + found);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Automatic BFV discovery failed: " + ex.Message);
        }
    }

    private async Task BrowseBfvAsync()
    {
        var picked = await Context.Dialogs.PickFileAsync(T("选择 bfv.exe"), "bfv.exe", ".exe", BfvPath).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(picked))
            return;
        var normalized = BfvLocator.NormalizeGamePath(picked);
        if (normalized is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("BFV 路径"), T("选择的文件不是 bfv.exe，请重新选择。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        Context.Settings.BfvPath = normalized;
        BfvPath = normalized;
        NotifyUnsavedSettingsChanged();
        Context.Log.Info("BFV path set by user: " + normalized);
    }

    private void UseDefaultDll()
    {
        var path = Context.Paths.FindRuntimeDll() ?? string.Empty;
        _dllExplicit = false;
        Context.Settings.TongaDllPath = path;
        Context.Settings.TongaDllPathExplicit = false;
        TongaDllPath = path;
        NotifyUnsavedSettingsChanged();
        Context.Log.Info("Tonga.dll path reset to the default location.");
        _ = RefreshDllHashAsync();
    }

    private async Task BrowseDllAsync()
    {
        var picked = await Context.Dialogs.PickFileAsync(T("选择 Tonga.dll"), "Tonga.dll", ".dll", TongaDllPath).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(picked))
            return;
        if (!File.Exists(picked))
            return;
        _dllExplicit = true;
        Context.Settings.TongaDllPath = picked;
        Context.Settings.TongaDllPathExplicit = true;
        TongaDllPath = picked;
        NotifyUnsavedSettingsChanged();
        Context.Log.Info("Tonga.dll path set by user.");
        await RefreshDllHashAsync().ConfigureAwait(true);
    }

    private async Task SaveSettingsAsync()
    {
        BotRepositoryError = string.Empty;
        BotMirrorError = string.Empty;
        BotBranchError = string.Empty;
        LauncherUpdateRepositoryError = string.Empty;
        LauncherUpdateMirrorError = string.Empty;
        ModCatalogRepositoryError = string.Empty;
        ModCatalogMirrorError = string.Empty;
        ModCatalogBranchError = string.Empty;
        if (!TryValidateBotSourceFields(out var botRepository, out var botMirror))
            return;
        var requestedBotBranch = Context.Settings.BotPluginBranch;
        if (BotPluginBranchPolicy.AllowSelection)
        {
            if (!BotPluginBranchPolicy.TryParse(BotPluginBranch, out var parsedBotBranch))
            {
                BotBranchError = T("请输入有效的 Git 分支名（例如 main 或 dev/bot-branch）");
                return;
            }
            requestedBotBranch = parsedBotBranch!;
        }
        if (!TryValidateModCatalogSourceFields(out var catalogRepository, out var catalogMirror))
            return;
        if (!ModCatalogBranchPolicy.TryParse(ModCatalogBranch, out var parsedCatalogBranch))
        {
            ModCatalogBranchError = T("请输入有效的 Git 分支名（例如 main 或 dev/catalog）");
            return;
        }
        var requestedCatalogBranch = parsedCatalogBranch!;
        if (!LauncherUpdateRepository.TryParse(LauncherUpdateRepositoryUrl, out var updateRepository) || updateRepository is null)
        {
            LauncherUpdateRepositoryError = T("请输入有效的 GitHub 仓库地址");
            return;
        }
        var updateMirror = LauncherUpdateRepository.ResolveMirror(LauncherUpdateMirrorUrl);
        if (!string.IsNullOrWhiteSpace(LauncherUpdateMirrorUrl) && updateMirror is null)
        {
            LauncherUpdateMirrorError = T("请输入有效的 CNB 镜像仓库地址，或将镜像留空");
            return;
        }
        if (!updateRepository.IsOfficial && updateMirror?.IsOfficialCnbMirror == true)
        {
            LauncherUpdateMirrorError = T("自定义主仓库需要填写对应的 CNB 镜像，或将镜像留空");
            return;
        }

        var previousBot = BotPluginRepository.Resolve(Context.Settings.BotPluginRepositoryUrl);
        var previousBotMirror = BotPluginRepository.ResolveMirror(Context.Settings.BotPluginMirrorUrl);
        var previousBotBranch = BotPluginBranchPolicy.Resolve(Context.Settings.BotPluginBranch);
        var nextBotBranch = BotPluginBranchPolicy.Resolve(requestedBotBranch);
        var botSourceChanged =
            !string.Equals(previousBot.Url, botRepository.Url, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(previousBotMirror?.Url ?? string.Empty, botMirror?.Url ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        var botChanged = botSourceChanged ||
                         !string.Equals(previousBotBranch, nextBotBranch, StringComparison.Ordinal);
        if (botChanged && IsBotOperationRunning?.Invoke() == true)
        {
            var busyMessage = BotPluginBranchPolicy.AllowSelection
                ? "人机插件操作进行中，请完成后再更换仓库或分支。"
                : "人机插件操作进行中，请完成后再更换仓库。";
            await Context.Dialogs.ShowMessageAsync(T("人机仓库"),
                T(busyMessage), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var previousUpdate = LauncherUpdateRepository.Resolve(Context.Settings.LauncherUpdateRepositoryUrl);
        var previousUpdateMirror = LauncherUpdateRepository.ResolveMirror(Context.Settings.LauncherUpdateMirrorUrl);
        var updateChanged = !string.Equals(previousUpdate.Url, updateRepository.Url, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(previousUpdateMirror?.Url ?? string.Empty, updateMirror?.Url ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase);
        if (updateChanged && IsLauncherUpdateOperationRunning?.Invoke() == true)
        {
            await Context.Dialogs.ShowMessageAsync(T("更新仓库"),
                T("启动器更新操作进行中，请完成后再更换更新仓库。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var settings = Context.Settings;
        var previousBfvPathSetting = settings.BfvPath;
        var previousTongaDllPathSetting = settings.TongaDllPath;
        var previousTongaDllExplicitSetting = settings.TongaDllPathExplicit;
        var previousBotRepositorySetting = settings.BotPluginRepositoryUrl;
        var previousBotMirrorSetting = settings.BotPluginMirrorUrl;
        var previousBotBranchSetting = settings.BotPluginBranch;
        var previousUpdateRepositorySetting = settings.LauncherUpdateRepositoryUrl;
        var previousUpdateMirrorSetting = settings.LauncherUpdateMirrorUrl;
        var previousCatalogRepositorySetting = settings.ModCatalogRepositoryUrl;
        var previousCatalogMirrorSetting = settings.ModCatalogMirrorUrl;
        var previousCatalogBranchSetting = settings.ModCatalogBranch;
        var previousAutoCheckSetting = settings.AutoCheckLauncherUpdates;
        var previousControlHostSetting = settings.ControlHost;
        var previousControlPortSetting = settings.ControlPort;
        var previousRconTimeoutSetting = settings.RconAuthTimeoutSeconds;
        var settingsSaved = false;
        try
        {
            settings.BfvPath = BfvPath.Trim();
            settings.TongaDllPath = TongaDllPath.Trim();
            settings.TongaDllPathExplicit = _dllExplicit;
            settings.BotPluginRepositoryUrl = botRepository.Url;
            settings.BotPluginMirrorUrl = botMirror?.Url ?? string.Empty;
            settings.BotPluginBranch = requestedBotBranch;
            settings.LauncherUpdateRepositoryUrl = updateRepository.Url;
            settings.LauncherUpdateMirrorUrl = updateMirror?.Url ?? string.Empty;
            settings.ModCatalogRepositoryUrl = catalogRepository.Url;
            settings.ModCatalogMirrorUrl = catalogMirror?.Url ?? string.Empty;
            settings.ModCatalogBranch = requestedCatalogBranch;
            settings.AutoCheckLauncherUpdates = AutoCheckLauncherUpdates;
            settings.ControlHost = string.IsNullOrWhiteSpace(ControlHost) ? "127.0.0.1" : ControlHost.Trim();
            settings.ControlPort = (int)Math.Round(ControlPort);
            settings.RconAuthTimeoutSeconds = (int)Math.Round(RconAuthTimeoutSeconds);
            Context.SaveSettings();
            settingsSaved = true;
            BotPluginRepositoryUrl = botRepository.Url;
            BotPluginMirrorUrl = settings.BotPluginMirrorUrl;
            if (BotPluginBranchPolicy.AllowSelection)
                BotPluginBranch = requestedBotBranch;
            LauncherUpdateRepositoryUrl = updateRepository.Url;
            LauncherUpdateMirrorUrl = settings.LauncherUpdateMirrorUrl;
            ModCatalogRepositoryUrl = catalogRepository.Url;
            ModCatalogMirrorUrl = settings.ModCatalogMirrorUrl;
            ModCatalogBranch = requestedCatalogBranch;
            ControlHost = settings.ControlHost;
            StatusMessage = T("设置已保存。");
            _statusSeverity = RuntimeStatusSeverity.Success;
            OnPropertyChanged(nameof(StatusSeverity));
            Context.Log.Info("Launcher settings saved.");
            NotifyUnsavedSettingsChanged();
            _ = RefreshDllHashAsync();

            if (botChanged)
            {
                if (OnBotRepositoryChangedAsync is not null)
                    await OnBotRepositoryChangedAsync().ConfigureAwait(true);
            }
            else if (OnBotLocalRefreshAsync is not null)
            {
                await OnBotLocalRefreshAsync().ConfigureAwait(true);
            }
            if (updateChanged)
            {
                if (OnLauncherUpdateRepositoryChangedAsync is not null)
                    await OnLauncherUpdateRepositoryChangedAsync().ConfigureAwait(true);
            }
            else if (AutoCheckLauncherUpdates && !previousAutoCheckSetting && OnAutoCheckEnabledAsync is not null)
            {
                await OnAutoCheckEnabledAsync().ConfigureAwait(true);
            }
            if (BotPluginBranchPolicy.AllowSelection && botSourceChanged && FetchBotBranchesAsync is not null)
                _ = RefreshBotBranchesAsync();
            if (FetchModCatalogBranchesAsync is not null)
                _ = RefreshModCatalogBranchesAsync();
        }
        catch (Exception ex)
        {
            if (!settingsSaved)
            {
                settings.BfvPath = previousBfvPathSetting;
                settings.TongaDllPath = previousTongaDllPathSetting;
                settings.TongaDllPathExplicit = previousTongaDllExplicitSetting;
                settings.BotPluginRepositoryUrl = previousBotRepositorySetting;
                settings.BotPluginMirrorUrl = previousBotMirrorSetting;
                settings.BotPluginBranch = previousBotBranchSetting;
                settings.LauncherUpdateRepositoryUrl = previousUpdateRepositorySetting;
                settings.LauncherUpdateMirrorUrl = previousUpdateMirrorSetting;
                settings.ModCatalogRepositoryUrl = previousCatalogRepositorySetting;
                settings.ModCatalogMirrorUrl = previousCatalogMirrorSetting;
                settings.ModCatalogBranch = previousCatalogBranchSetting;
                settings.AutoCheckLauncherUpdates = previousAutoCheckSetting;
                settings.ControlHost = previousControlHostSetting;
                settings.ControlPort = previousControlPortSetting;
                settings.RconAuthTimeoutSeconds = previousRconTimeoutSetting;
                NotifyUnsavedSettingsChanged();
            }
            Context.Log.Warn("Could not save launcher settings: " + ex.Message);
            StatusMessage = T("无法保存设置，请检查文件权限后重试。");
            _statusSeverity = RuntimeStatusSeverity.Error;
            OnPropertyChanged(nameof(StatusSeverity));
        }
    }

    private async Task ApplyRconPasswordAsync()
    {
        var newPassword = RconPassword;
        if (string.IsNullOrEmpty(newPassword))
        {
            if (!await Context.Dialogs.ConfirmAsync(T("RCON 密码"),
                    T("当前密码为空，生成新密码并保存？"), T("生成并保存"), T("取消")).ConfigureAwait(true))
                return;
            var config = Context.Config.Clone();
            config.RconPassword = string.Empty;
            newPassword = config.EnsureRconPassword();
            RconPassword = newPassword;
        }
        if (string.Equals(newPassword, Context.Config.RconPassword, StringComparison.Ordinal))
        {
            Context.Log.Info("RCON password unchanged.");
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("保存 RCON 密码"), T("重启游戏后生效。"),
                T("保存"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;
        try
        {
            Context.Config.RconPassword = newPassword;
            TongaConfigStore.Save(Context.Config, Context.Paths);
            Context.Log.Info("RCON password written to Tonga.cfg (value hidden).");
            StatusMessage = T("RCON 密码已保存，重启游戏后生效。");
            _statusSeverity = RuntimeStatusSeverity.Success;
            OnPropertyChanged(nameof(StatusSeverity));
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not save RCON password: " + ex.Message);
            await Context.Dialogs.ShowMessageAsync(T("保存 RCON 密码"),
                T("无法保存配置，请检查文件权限后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
    }

    private async Task ReloadConfigAsync()
    {
        try
        {
            var config = TongaConfig.Load(Context.Paths);
            Context.ReplaceConfig(config);
            RconPassword = config.RconPassword;
            Context.Log.Info("Tonga.cfg reloaded.");
            StatusMessage = T("已重新加载 Tonga.cfg。");
            _statusSeverity = RuntimeStatusSeverity.Success;
            OnPropertyChanged(nameof(StatusSeverity));
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not reload Tonga.cfg: " + ex.Message);
            await Context.Dialogs.ShowMessageAsync(T("TONGA 配置"),
                T("重新加载配置失败，请重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
    }

    private async Task ImportLegacyHostDefaultsAsync()
    {
        if (!File.Exists(Context.Paths.ConfigPath))
        {
            await Context.Dialogs.ShowMessageAsync(T("导入旧版主机默认值"), T("未找到 Tonga.cfg。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("导入旧版主机默认值"),
                T("将从 Tonga.cfg 导入服务器名称、人数、刷新率、兵力值、回合时间和准备阶段等非密码字段到启动器配置；不会修改 Tonga.cfg，也不会导入加入密码或 RCON 密码。继续？"),
                T("导入"), T("取消")).ConfigureAwait(true))
            return;
        try
        {
            var legacy = TongaConfig.Load(Context.Paths);
            var imported = LegacyTongaHostImport.ReadNonSecretHostDefaults(legacy);
            var room = Context.RoomProfile.Clone();
            room.ServerName = imported.ServerName;
            room.MaxPlayers = imported.MaxPlayers;
            room.TickRate = imported.TickRate;
            room.DisablePreRound = imported.DisablePreRound;
            room.IsSpectator = imported.IsSpectator;
            var rules = Context.ServerSettingsProfile.Clone();
            rules.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], imported.TicketCountScale);
            rules.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey], imported.RoundTimeLimit);
            if (File.Exists(Context.Paths.RoomProfilePath))
                File.Copy(Context.Paths.RoomProfilePath, Context.Paths.RoomProfilePath + ".bak", overwrite: true);
            if (File.Exists(Context.Paths.ServerSettingsProfilePath))
                File.Copy(Context.Paths.ServerSettingsProfilePath, Context.Paths.ServerSettingsProfilePath + ".bak", overwrite: true);
            Context.SaveRoomProfile(room);
            Context.SaveServerSettingsProfile(rules);
            Context.Log.Info("Imported non-secret host defaults from Tonga.cfg (passwords not imported).");
            await Context.Dialogs.ShowMessageAsync(T("导入旧版主机默认值"),
                T("已导入 Tonga.cfg 的非密码主机默认值；不会导入密码。"), UserMessageKind.Information).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not import Tonga.cfg host defaults: " + ex.Message);
            await Context.Dialogs.ShowMessageAsync(T("导入旧版主机默认值"),
                T("无法读取 Tonga.cfg，请检查文件后重试。"), UserMessageKind.Error).ConfigureAwait(true);
        }
    }

    private async Task CopyDiagnosticsAsync()
    {
        try
        {
            var running = BfvLocator.FindRunning();
            var dllPath = ResolveDisplayedDllPath();
            string sha;
            try { sha = string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath) ? "not found" : ComputeSha256(dllPath) ?? ""; }
            catch { sha = "unreadable"; }
            var sb = new StringBuilder();
            sb.AppendLine("Tonga-Pilot (independent rewrite) " + Context.Version.Number);
            sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("OS: " + Environment.OSVersion);
            sb.AppendLine("64-bit process: " + Environment.Is64BitProcess);
            sb.AppendLine("Tonga.cfg: " + Context.Paths.ConfigPath);
            sb.AppendLine("Launcher settings: " + Context.Paths.LauncherSettingsPath);
            sb.AppendLine("Launcher log: " + Context.Paths.LauncherLogPath);
            sb.AppendLine("Launcher data: " + Context.Paths.LauncherDataDirectory);
            sb.AppendLine("Room profile: " + Context.Paths.RoomProfilePath);
            sb.AppendLine("Server rules profile: " + Context.Paths.ServerSettingsProfilePath);
            sb.AppendLine("Portable launcher mode: " + (Context.Paths.IsPortableLauncherData ? "yes" : "no"));
            sb.AppendLine("BFV path: " + (BfvPath.Trim().Length == 0 ? "(not set)" : BfvPath.Trim()));
            sb.AppendLine("Bot plugin repository: " + BotPluginRepository.Resolve(Context.Settings.BotPluginRepositoryUrl).Url);
            if (BotPluginBranchPolicy.AllowSelection)
                sb.AppendLine("Bot plugin branch: " + BotPluginBranchPolicy.Resolve(Context.Settings.BotPluginBranch));
            sb.AppendLine("Bot plugin CNB mirror: " +
                          (BotPluginRepository.ResolveMirror(Context.Settings.BotPluginMirrorUrl)?.Url ?? "(disabled)"));
            sb.AppendLine("Launcher update repository: " + LauncherUpdateRepository.Resolve(Context.Settings.LauncherUpdateRepositoryUrl).Url);
            sb.AppendLine("Launcher update CNB mirror: " +
                          (LauncherUpdateRepository.ResolveMirror(Context.Settings.LauncherUpdateMirrorUrl)?.Url ?? "(disabled)"));
            sb.AppendLine("MOD catalog GitHub repository: " +
                          ModCatalogRepository.Resolve(Context.Settings.ModCatalogRepositoryUrl).Url);
            sb.AppendLine("MOD catalog branch: " +
                          ModCatalogBranchPolicy.Resolve(Context.Settings.ModCatalogBranch));
            sb.AppendLine("MOD catalog CNB mirror: " +
                          (ModCatalogRepository.ResolveMirror(Context.Settings.ModCatalogMirrorUrl)?.Url ??
                           "(disabled)"));
            sb.AppendLine("Auto check launcher updates: " + (Context.Settings.AutoCheckLauncherUpdates ? "yes" : "no"));
            sb.AppendLine("Forced offline after launch: enabled (runtime handshake required)");
            sb.AppendLine("Running BFV: " + (running is null ? "no" :
                $"PID {running.Pid}, Tonga.dll={running.TongaModuleState}, EAAC={BfvLocator.IsEaacActive()}"));
            sb.AppendLine("EAAC processes: " + string.Join(", ", BfvLocator.GetEaacProcessNames()));
            sb.AppendLine("Tonga.dll path: " + (dllPath.Length == 0 ? "(not set)" : dllPath));
            sb.AppendLine("Tonga.dll source: " + DescribeDllSource(dllPath));
            sb.AppendLine("Tonga.dll default locations: launcher=" + Context.Paths.LauncherRuntimeDllPath + "; TONGA data=" + Context.Paths.InstalledRuntimeDllPath);
            sb.AppendLine("Tonga.dll SHA-256: " + sha);
            sb.AppendLine("Control endpoint: " + (string.IsNullOrWhiteSpace(ControlHost) ? "127.0.0.1" : ControlHost.Trim()) +
                          ":" + (Context.Settings.ControlPort == 0 ? "(auto)" : Context.Settings.ControlPort.ToString()));
            sb.AppendLine("RCON auth timeout: " + Context.Settings.RconAuthTimeoutSeconds + " s");
            sb.AppendLine("RCON status: " + (Context.IsRconAuthenticated ? "authenticated" : "not connected"));
            sb.AppendLine("Server directory: " + Context.DirectoryStatus.RoomCount + " rooms; " + Context.DirectoryStatus.Text);
            var eaacPath = BfvLocator.NormalizeGamePath(Context.Settings.BfvPath);
            sb.AppendLine("EAAC handling: temporary rename implemented (active exe <-> .bak); current=" +
                          (eaacPath is null ? "BFV path unavailable" :
                              EaacBypass.IsTemporarilyDisabled(eaacPath) ? "temporarily disabled (.bak present)" : "normal or not installed"));
            if (await Context.Dialogs.CopyTextAsync(sb.ToString()).ConfigureAwait(true))
            {
                Context.Log.Info("Diagnostics copied (no passwords included).");
                StatusMessage = T("诊断信息已复制到剪贴板。");
                _statusSeverity = RuntimeStatusSeverity.Success;
                OnPropertyChanged(nameof(StatusSeverity));
            }
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not copy diagnostics: " + ex.Message);
        }
    }

    private async Task OpenDataDirectoryAsync()
    {
        if (!Directory.Exists(Context.Paths.RoamingDirectory))
        {
            await Context.Dialogs.ShowMessageAsync(T("TONGA 数据目录"), T("TONGA 数据目录不存在。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        await Context.Dialogs.OpenPathAsync(Context.Paths.RoamingDirectory).ConfigureAwait(true);
    }

    private async Task OpenLauncherDirectoryAsync()
    {
        if (!Directory.Exists(Context.Paths.BaseDirectory))
        {
            await Context.Dialogs.ShowMessageAsync(T("启动器目录"), T("启动器目录不存在。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        await Context.Dialogs.OpenPathAsync(Context.Paths.BaseDirectory).ConfigureAwait(true);
    }

    private async Task OpenLauncherLogAsync()
    {
        var target = File.Exists(Context.Paths.LauncherLogPath) ? Context.Paths.LauncherLogPath :
            Directory.Exists(Context.Paths.LauncherDataDirectory) ? Context.Paths.LauncherDataDirectory : null;
        if (target is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("启动器日志"), T("启动器日志尚未创建。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        await Context.Dialogs.OpenPathAsync(target).ConfigureAwait(true);
    }

    private async Task ShowProtocolHelpAsync()
    {
        var source =
            T("禁止使用启动器进入《战地 5》官方服务器和官方社区服务器；仅允许用于 TONGA 服务器与已授权的私有局域网服务器。") + "\r\n" +
            T("启动游戏后强制自动离线，不提供关闭选项；所选 Tonga.dll 必须支持强制离线握手，否则启动器会拒绝启动或连接。") + "\r\n" +
            T("Tonga-Pilot 需要本机已安装的 BFV、Tonga.dll 和 TONGA 服务。\r\n" +
              "启动游戏时会临时调整 EAAC 文件，注入成功后恢复；返回启动页或退出时也会恢复。\r\n" +
              "只有连接认证成功后，才会显示在线和局域网功能。\r\n" +
              "局域网运行时模式需要双方使用支持该模式的 Tonga.dll；支持同网段自动发现和单个目标的跨子网定向查询，不支持 IPv6、中继或绕过 EA/Steam 的完全离线模式。\r\n" +
              "关闭启动器时，如本次启动器跟踪的 BFV 仍在运行，会先确认并关闭游戏，再退出启动器。");
        await Context.Dialogs.ShowMessageAsync(T("协议与边界说明"), source, UserMessageKind.Information).ConfigureAwait(true);
    }

    private async Task DisconnectAsync()
    {
        await Context.Runtime.DisconnectAsync().ConfigureAwait(true);
        StatusMessage = T("已断开本地控制连接。");
        _statusSeverity = RuntimeStatusSeverity.Info;
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(CanDisconnect));
        DisconnectCommand.RaiseCanExecuteChanged();
    }

    private void HandleCommandError(Exception ex)
    {
        Context.Log.Error("Settings command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync(T("设置与诊断"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    protected override void RefreshLocalization()
    {
        OnPropertyChanged(nameof(SelectedDllSource));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    public override void Dispose()
    {
        _botBranchFetchCts?.Cancel();
        _botBranchFetchCts?.Dispose();
        _botBranchFetchCts = null;
        _modCatalogBranchFetchCts?.Cancel();
        _modCatalogBranchFetchCts?.Dispose();
        _modCatalogBranchFetchCts = null;
        Context.Runtime.AccessChanged -= OnAccessChanged;
        Context.Runtime.StatusChanged -= OnRuntimeStatusChanged;
        base.Dispose();
    }
}
