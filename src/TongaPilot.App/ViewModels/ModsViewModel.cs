using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

/// <summary>
/// A read-only local .fbmod entry. Only local files that have not been added
/// to plugin management can be selected for the next installation.
/// </summary>
public sealed class CatalogModItemViewModel : ObservableObject
{
    private readonly Func<string, Task<ImageSource?>> _loadIcon;
    private readonly Action<string, bool> _selectionChanged;
    private ImageSource? _icon;
    private string _iconHash = string.Empty;
    private int _iconRequest;
    private string _title = string.Empty;
    private string _versionText = string.Empty;
    private string _metadataText = string.Empty;
    private string _updateText = string.Empty;
    private bool _hasUpdate;
    private bool _canShowDetails;
    private bool _selectable;
    private bool _isSelected;
    private bool _suppressSelectionCallback;

    public CatalogModItemViewModel(
        string id,
        Func<string, Task<ImageSource?>> loadIcon,
        Action<string, bool> selectionChanged,
        Func<string, Task> delete,
        Func<bool> canEdit,
        Func<string, Task> showDetails,
        Action<Exception> handleError)
    {
        Id = id;
        _loadIcon = loadIcon;
        _selectionChanged = selectionChanged;
        DeleteCommand = new AsyncRelayCommand(() => delete(Id), canEdit, handleError);
        ShowDetailsCommand = new AsyncRelayCommand(() => showDetails(Id), () => CanShowDetails, handleError);
    }

    public string Id { get; }
    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public string VersionText { get => _versionText; private set => SetProperty(ref _versionText, value); }
    public string MetadataText { get => _metadataText; private set => SetProperty(ref _metadataText, value); }
    public string UpdateText { get => _updateText; private set => SetProperty(ref _updateText, value); }
    public bool HasUpdate { get => _hasUpdate; private set => SetProperty(ref _hasUpdate, value); }
    public bool CanShowDetails
    {
        get => _canShowDetails;
        private set
        {
            if (SetProperty(ref _canShowDetails, value))
                ShowDetailsCommand.RaiseCanExecuteChanged();
        }
    }
    public bool Selectable { get => _selectable; private set => SetProperty(ref _selectable, value); }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            OnPropertyChanged();
            if (!_suppressSelectionCallback)
                _selectionChanged(Id, value);
        }
    }
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetProperty(ref _icon, value))
                OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
    public string DeleteLabel => LauncherLocalization.T("删除");
    public string ShowDetailsLabel => LauncherLocalization.T("查看插件详情");
    public string ShowDetailsButtonLabel => LauncherLocalization.T("详情");
    public AsyncRelayCommand DeleteCommand { get; }
    public AsyncRelayCommand ShowDetailsCommand { get; }

    public void Update(
        InstalledMod mod,
        ModCatalogDetailSnapshot? catalogDetail,
        InstalledMod? update,
        bool canManage,
        bool selected,
        bool canShowDetails)
    {
        Title = ModTitleResolver.Resolve(mod, catalogDetail);
        VersionText = CatalogModItemViewModel.FormatVersion(mod.Version);
        MetadataText = CatalogModItemViewModel.BuildMetadata(mod);
        HasUpdate = update is not null;
        UpdateText = update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        Selectable = !mod.Installed && canManage;
        _suppressSelectionCallback = true;
        try
        {
            if (_isSelected != selected)
            {
                _isSelected = selected;
                OnPropertyChanged(nameof(IsSelected));
            }
        }
        finally
        {
            _suppressSelectionCallback = false;
        }
        UpdateIcon(mod.IconHash);
        CanShowDetails = canShowDetails;
        OnPropertyChanged(nameof(DeleteLabel));
        OnPropertyChanged(nameof(ShowDetailsLabel));
        OnPropertyChanged(nameof(ShowDetailsButtonLabel));
        DeleteCommand.RaiseCanExecuteChanged();
    }

    internal static string FormatVersion(string? version) =>
        string.IsNullOrWhiteSpace(version)
            ? LauncherLocalization.T("版本未知")
            : LauncherLocalization.F("版本 {0}", version);

    internal static string BuildMetadata(InstalledMod mod)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Category))
            parts.Add(LauncherLocalization.F("分类：{0}", mod.Category));
        if (!string.IsNullOrWhiteSpace(mod.Author))
            parts.Add(LauncherLocalization.F("作者：{0}", mod.Author));
        var file = LauncherLocalization.F("文件：{0}", mod.Name);
        return parts.Count == 0 ? file : string.Join(" · ", parts) + "\n" + file;
    }

    private void UpdateIcon(string iconHash)
    {
        if (string.Equals(_iconHash, iconHash, StringComparison.Ordinal))
            return;
        _iconHash = iconHash;
        var request = ++_iconRequest;
        if (string.IsNullOrWhiteSpace(iconHash))
        {
            Icon = null;
            return;
        }
        _ = LoadIconAsync(iconHash, request);
    }

    private async Task LoadIconAsync(string iconHash, int request)
    {
        ImageSource? icon = null;
        try
        {
            icon = await _loadIcon(iconHash).ConfigureAwait(true);
        }
        catch
        {
            icon = null;
        }
        if (request == _iconRequest)
            Icon = icon;
    }
}

/// <summary>
/// A plugin in plugin management. Membership means it has been installed at
/// least once; the enable checkbox and order describe the next installation.
/// </summary>
public sealed class ManagedModItemViewModel : ObservableObject
{
    private readonly Func<string, Task<ImageSource?>> _loadIcon;
    private readonly Func<string, bool, bool> _toggle;
    private ImageSource? _icon;
    private string _iconHash = string.Empty;
    private int _iconRequest;
    private string _title = string.Empty;
    private string _versionText = string.Empty;
    private string _metadataText = string.Empty;
    private string _updateText = string.Empty;
    private string _stateText = string.Empty;
    private RuntimeStatusSeverity _stateSeverity;
    private bool _hasUpdate;
    private bool _canShowDetails;
    private bool _enabled;
    private bool _isPending;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private string _language = string.Empty;

    public ManagedModItemViewModel(
        string id,
        Func<string, Task<ImageSource?>> loadIcon,
        Func<bool> canEdit,
        Func<string, bool, bool> toggle,
        Action<string, int> move,
        Func<string, Task> uninstall,
        Func<string, Task> applyUpdate,
        Func<string, Task> showDetails,
        Action<Exception> handleError)
    {
        Id = id;
        _loadIcon = loadIcon;
        _toggle = toggle;
        MoveUpCommand = new RelayCommand(() => move(Id, -1), () => canEdit() && CanMoveUp);
        MoveDownCommand = new RelayCommand(() => move(Id, 1), () => canEdit() && CanMoveDown);
        UninstallCommand = new AsyncRelayCommand(() => uninstall(Id), canEdit, handleError);
        ApplyUpdateCommand = new AsyncRelayCommand(() => applyUpdate(Id), () => canEdit() && HasUpdate, handleError);
        ShowDetailsCommand = new AsyncRelayCommand(() => showDetails(Id), () => CanShowDetails, handleError);
    }

    public string Id { get; }
    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public string VersionText { get => _versionText; private set => SetProperty(ref _versionText, value); }
    public string MetadataText { get => _metadataText; private set => SetProperty(ref _metadataText, value); }
    public string UpdateText { get => _updateText; private set => SetProperty(ref _updateText, value); }
    public string StateText { get => _stateText; private set => SetProperty(ref _stateText, value); }
    public RuntimeStatusSeverity StateSeverity { get => _stateSeverity; private set => SetProperty(ref _stateSeverity, value); }
    public bool HasUpdate { get => _hasUpdate; private set => SetProperty(ref _hasUpdate, value); }
    public bool CanShowDetails
    {
        get => _canShowDetails;
        private set
        {
            if (SetProperty(ref _canShowDetails, value))
                ShowDetailsCommand.RaiseCanExecuteChanged();
        }
    }
    public bool CanMoveUp
    {
        get => _canMoveUp;
        private set
        {
            if (SetProperty(ref _canMoveUp, value))
                MoveUpCommand.RaiseCanExecuteChanged();
        }
    }
    public bool CanMoveDown
    {
        get => _canMoveDown;
        private set
        {
            if (SetProperty(ref _canMoveDown, value))
                MoveDownCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            if (!_toggle(Id, value))
            {
                OnPropertyChanged();
                return;
            }
            _enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CardOpacity));
        }
    }
    public double CardOpacity => _enabled ? 1.0 : 0.55;
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetProperty(ref _icon, value))
                OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
    public string DragHandleLabel => LauncherLocalization.T("拖动调整顺序");
    public string MoveUpLabel => LauncherLocalization.T("上移");
    public string MoveDownLabel => LauncherLocalization.T("下移");
    public string UninstallLabel => LauncherLocalization.T(_isPending ? "移除" : "卸载");
    public string ApplyUpdateLabel => LauncherLocalization.T("应用更新");
    public string ShowDetailsLabel => LauncherLocalization.T("查看插件详情");
    public string ShowDetailsButtonLabel => LauncherLocalization.T("详情");
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand UninstallCommand { get; }
    public AsyncRelayCommand ApplyUpdateCommand { get; }
    public AsyncRelayCommand ShowDetailsCommand { get; }

    public void Update(
        InstalledMod mod,
        int index,
        int count,
        InstalledMod? update,
        ModActiveBuildInfo? activeBuild,
        bool canShowDetails,
        ModCatalogDetailSnapshot? catalogDetail,
        bool isPending)
    {
        var previousIsPending = _isPending;
        var previousEnabled = _enabled;
        var language = LauncherLocalization.CurrentLanguage;
        var languageChanged = !string.Equals(_language, language, StringComparison.OrdinalIgnoreCase);
        _language = language;
        _isPending = isPending;
        _enabled = isPending || mod.Enabled;
        Title = ModTitleResolver.Resolve(mod, catalogDetail);
        VersionText = CatalogModItemViewModel.FormatVersion(mod.Version);
        MetadataText = CatalogModItemViewModel.BuildMetadata(mod);
        HasUpdate = !isPending && update is not null;
        UpdateText = isPending || update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;

        if (isPending)
        {
            StateText = LauncherLocalization.T("等待安装");
            StateSeverity = RuntimeStatusSeverity.Warning;
        }
        else
        {
            var active = activeBuild?.Mods.FirstOrDefault(built =>
                string.Equals(built.Id, mod.Id, StringComparison.Ordinal));
            var sameVersion = active is not null &&
                              string.Equals(active.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase);
            if (mod.Enabled)
            {
                if (sameVersion)
                {
                    StateText = LauncherLocalization.T("已启用 · 已安装");
                    StateSeverity = RuntimeStatusSeverity.Success;
                }
                else
                {
                    StateText = LauncherLocalization.T("已启用 · 待重新安装");
                    StateSeverity = RuntimeStatusSeverity.Warning;
                }
            }
            else if (active is not null)
            {
                StateText = LauncherLocalization.T("未启用 · 重新安装后移除");
                StateSeverity = RuntimeStatusSeverity.Warning;
            }
            else
            {
                StateText = LauncherLocalization.T("未启用");
                StateSeverity = RuntimeStatusSeverity.Neutral;
            }
        }

        UpdateIcon(mod.IconHash);
        CanShowDetails = canShowDetails;
        if (previousEnabled != _enabled)
        {
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(CardOpacity));
        }
        if (previousIsPending != _isPending || languageChanged)
        {
            OnPropertyChanged(nameof(UninstallLabel));
        }
        if (languageChanged)
        {
            OnPropertyChanged(nameof(DragHandleLabel));
            OnPropertyChanged(nameof(MoveUpLabel));
            OnPropertyChanged(nameof(MoveDownLabel));
            OnPropertyChanged(nameof(ApplyUpdateLabel));
            OnPropertyChanged(nameof(ShowDetailsLabel));
            OnPropertyChanged(nameof(ShowDetailsButtonLabel));
        }
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        UninstallCommand.RaiseCanExecuteChanged();
        ApplyUpdateCommand.RaiseCanExecuteChanged();
        ShowDetailsCommand.RaiseCanExecuteChanged();
    }

    public void UpdatePosition(int index, int count)
    {
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
    }

    private void UpdateIcon(string iconHash)
    {
        if (string.Equals(_iconHash, iconHash, StringComparison.Ordinal))
            return;
        _iconHash = iconHash;
        var request = ++_iconRequest;
        if (string.IsNullOrWhiteSpace(iconHash))
        {
            Icon = null;
            return;
        }
        _ = LoadIconAsync(iconHash, request);
    }

    private async Task LoadIconAsync(string iconHash, int request)
    {
        ImageSource? icon = null;
        try
        {
            icon = await _loadIcon(iconHash).ConfigureAwait(true);
        }
        catch
        {
            icon = null;
        }
        if (request == _iconRequest)
            Icon = icon;
    }
}

public sealed class ModsViewModel : LocalizedViewModelBase
{
    private bool _busy;
    private string _statusMessage = string.Empty;
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private ModActiveBuildInfo? _activeBuildInfo;
    private bool _hasPendingBuildChanges;
    private bool _canManage;
    private bool _canSaveChanges;
    private int _pendingChangeCount;
    private string _catalogQuery = string.Empty;
    private readonly List<string> _pendingLocalIds = new();
    private readonly List<string> _queueOrder = new();
    private readonly List<string> _knownInstalledOrder = new();
    private readonly HashSet<string> _pendingCleanupIds = new(StringComparer.Ordinal);
    private readonly ModCatalogDetailService _modCatalogDetails;
    private readonly Dictionary<string, ModCatalogDetailSnapshot?> _detailSnapshots = new(StringComparer.Ordinal);
    private ModInstallValidationResult _queueInstallValidation = ModInstallValidationResult.Empty;
    private string _installCheckText = string.Empty;
    private RuntimeStatusSeverity _installCheckSeverity = RuntimeStatusSeverity.Neutral;
    private bool _rebuildAfterUninstallPending;
    private int _suppressModsChangedRefresh;

    public ModsViewModel(LauncherContext context)
        : base(context, PageIds.Mods, "MOD 管理", isFeaturePage: false)
    {
        _modCatalogDetails = new ModCatalogDetailService(Context.Paths);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy, HandleCommandError);
        OpenModsFolderCommand = new AsyncRelayCommand(OpenModsFolderAsync, () => !IsBusy, HandleCommandError);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy && !Context.ModBuilder.IsBuilding, HandleCommandError);
        SaveChangesCommand = new AsyncRelayCommand(
            async () =>
            {
                await SaveChangesAsync().ConfigureAwait(true);
            },
            () => !IsBusy && !Context.ModBuilder.IsBuilding && _canSaveChanges,
            HandleCommandError);
        OpenCatalogCommand = new AsyncRelayCommand(OpenCatalogAsync, () => true, HandleCommandError);
        Context.Mods.Changed += OnModsChanged;
        Context.ModBuilder.Changed += OnModsChanged;
        if (!string.IsNullOrWhiteSpace(Context.Mods.LoadError))
        {
            _statusMessage = T("MOD 列表无法读取。请检查配置文件或重新导入 MOD。");
            _statusSeverity = RuntimeStatusSeverity.Error;
        }
        RefreshItems();
    }

    public ObservableCollection<CatalogModItemViewModel> CatalogItems { get; } = new();
    public ObservableCollection<CatalogModItemViewModel> VisibleCatalogItems { get; } = new();
    public ObservableCollection<ManagedModItemViewModel> ManagedItems { get; } = new();
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand OpenModsFolderCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SaveChangesCommand { get; }
    public AsyncRelayCommand OpenCatalogCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!SetProperty(ref _busy, value))
                return;
            RefreshItems();
        }
    }

    public bool HasItems => CatalogItems.Count > 0;
    public bool HasVisibleCatalogItems => VisibleCatalogItems.Count > 0;
    public bool HasCatalogQuery => !string.IsNullOrWhiteSpace(_catalogQuery);
    public bool ShowCatalogNoMatches => HasItems && !HasVisibleCatalogItems;
    public bool HasManagedItems => ManagedItems.Count > 0;
    public bool HasActiveBuild => Context.ModBuilder.HasActiveBuild;
    public bool HasPendingBuildChanges => _hasPendingBuildChanges;
    public bool IsBuilding => Context.ModBuilder.IsBuilding;
    public bool CanManage => _canManage;

    public string EmptyText => T("本地插件目录为空。请点击“导入”或将 .fbmod 拖入插件目录后点击“刷新”。");
    public string NoCatalogSearchMatchesText => T("没有找到匹配的本地插件。请调整关键词或清除搜索。");
    public string CatalogSearchPlaceholder => T("搜索本地插件、作者、分类或文件名");
    public string CatalogSearchSummary => F("显示 {0} / {1} 个", VisibleCatalogItems.Count, CatalogItems.Count);
    public string CatalogSearchPreservesSelectionHint => T("不改变勾选");
    public string EmptyManagementText => T("暂未安装插件");
    public string CatalogSummaryText => F("本地 {0} 个", Context.Mods.GetSummary().Installed);
    public string ManagedSummaryText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            var installed = _activeBuildInfo?.Mods.Count ?? 0;
            return F("已启用 {0} 个 · 已安装 {1} 个 · 待安装 {2} 个",
                summary.Enabled, installed, _pendingLocalIds.Count);
        }
    }
    public bool HasUpdateNotice => Context.Mods.GetSummary().UpdatesAvailable > 0;
    public string UpdateNoticeText
    {
        get
        {
            var updates = Context.Mods.GetSummary().UpdatesAvailable;
            return updates > 0
                ? F("有 {0} 个新版本已导入。已安装的旧版本可在右侧应用更新；否则直接选择新版本安装。", updates)
                : string.Empty;
        }
    }
    public string CatalogSectionLabel => T("本地插件目录");
    public string ManagementSectionLabel => T("插件管理");
    public string ImportLabel => T("导入");
    public string OpenFolderLabel => T("打开插件目录");
    public string RefreshLabel => T("刷新");
    public string MoveUpLabel => T("上移");
    public string MoveDownLabel => T("下移");
    public string UninstallLabel => T("卸载");
    public string ApplyUpdateLabel => T("应用更新");
    public string SaveChangesLabel => T("保存修改");
    public string OpenCatalogLabel => T("浏览模组库");
    public string DragHandleLabel => T("拖动调整顺序");
    public string QueueOrderHint => T("列表顺序即最终安装顺序；待安装插件默认追加在已安装插件之后，可直接拖动到任意位置。");
    public string UsageNotice => T("使用前请先仔细阅读详情页面或来源页的模组说明，运行相关问题可在GitHub反馈，模组相关问题请联系原作者");
    public string InstallCheckText => _installCheckText;
    public RuntimeStatusSeverity InstallCheckSeverity => _installCheckSeverity;
    public bool HasInstallCheckText => !string.IsNullOrWhiteSpace(_installCheckText);
    public bool RequiresLeavePrompt =>
        ModManagementState.EvaluateLeavePrompt(Context.Mods.Mods, Context.ModBuilder.GetActiveBuildInfo()).ShouldPrompt;
    public string OrderHint => T("左侧勾选后插件默认追加到右侧已安装插件之后；右侧列表顺序即最终安装顺序，可拖动到任意位置，确认检查结果后点击“保存修改”。");
    public string CatalogHint => T("导入或拖入 .fbmod 到插件目录后，点击“刷新”即可获取。");
    public string CatalogQuery
    {
        get => _catalogQuery;
        set
        {
            if (!SetProperty(ref _catalogQuery, value ?? string.Empty))
                return;
            ApplyCatalogFilter();
        }
    }
    public string InstallStateText
    {
        get
        {
            var totalChanges = ModManagementState.CountPendingInstallChanges(
                _pendingChangeCount, _pendingLocalIds.Count);
            if (HasActiveBuild && _activeBuildInfo is null)
                return T("已安装记录异常，请重新安装或卸载插件。");
            if (totalChanges > 0)
            {
                if (_queueInstallValidation.HasErrors)
                    return F("有 {0} 项改动；请先处理安装前检查发现的问题。", totalChanges);
                if (_activeBuildInfo is null && _pendingChangeCount > 0)
                {
                    return _queueInstallValidation.RequiresConfirmation
                        ? F("有 {0} 项改动，确认后点击“保存修改”并重新安装；有 {1} 个风险项需要确认。",
                            totalChanges, _queueInstallValidation.RiskCount)
                        : F("有 {0} 项改动，确认后点击“保存修改”并重新安装。", totalChanges);
                }
                return _queueInstallValidation.RequiresConfirmation
                    ? F("有 {0} 项改动，确认后点击“保存修改”；有 {1} 个风险项需要确认。",
                        totalChanges, _queueInstallValidation.RiskCount)
                    : F("有 {0} 项改动，确认后点击“保存修改”。", totalChanges);
            }
            return string.Empty;
        }
    }
    public bool HasInstallStateText => !string.IsNullOrWhiteSpace(InstallStateText);
    public string StatusMessage => _statusMessage;
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    public override void OnActivated()
    {
        RefreshItems();
    }

    public override void OnDeactivated()
    {
    }

    public override async Task<bool> ConfirmLeaveAsync()
    {
        var state = ModManagementState.EvaluateLeavePrompt(
            Context.Mods.Mods, Context.ModBuilder.GetActiveBuildInfo());
        if (!state.ShouldPrompt)
            return true;

        var message = state.RebuildRequired
            ? (_rebuildAfterUninstallPending
                ? F("卸载已生效；剩余 {0} 个已启用插件尚未重新安装，卸载操作无法通过丢弃修改撤销。保存修改会重新安装这些插件；丢弃修改会清除未保存的草稿和待安装队列并返回，启动游戏时不会加载它们。",
                    state.PendingChangeCount)
                : F("当前有 {0} 个已启用插件尚未重新安装。保存修改会重新安装这些插件；丢弃修改会清除未保存的草稿和待安装队列并返回，启动游戏时不会加载它们，已生效的卸载或应用更新不会撤销。",
                    state.PendingChangeCount))
            : F("有 {0} 项启用或排序修改尚未保存。保存修改会应用这些修改；丢弃修改会恢复当前活动安装配置并清空待安装队列，已生效的卸载或应用更新不会撤销。",
                state.PendingChangeCount);
        var choice = await Context.Dialogs.ChooseAsync(
            T("离开 MOD 管理"),
            message,
            new[] { T("保存修改并返回"), T("丢弃修改并返回"), T("取消") }).ConfigureAwait(true);
        if (choice == 0)
            return await SaveChangesAsync().ConfigureAwait(true);
        if (choice != 1)
            return false;
        return DiscardDraftAndLeave();
    }

    private bool DiscardDraftAndLeave()
    {
        var activeBuild = Context.ModBuilder.GetActiveBuildInfo();
        try
        {
            SuppressModsChangedRefresh(() =>
            {
                if (activeBuild is not null)
                {
                    Context.Mods.RestoreFromActiveBuild(
                        activeBuild.Mods.Select(mod => mod.Id).ToArray());
                }
                else
                {
                    Context.Mods.DiscardPendingChanges();
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(T("无法恢复已安装的 MOD 配置，请重试。"), RuntimeStatusSeverity.Error);
            RefreshItems();
            return false;
        }

        _pendingLocalIds.Clear();
        _queueOrder.Clear();
        _knownInstalledOrder.Clear();
        _rebuildAfterUninstallPending = false;
        ClearStatus();
        RefreshItems();
        return true;
    }

    private async Task OpenCatalogAsync()
    {
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.ModCatalog).ConfigureAwait(true);
    }

    private async Task ShowDetailsAsync(string id)
    {
        var mod = Context.Mods.Mods.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.Ordinal));
        var details = mod is null ? null : _modCatalogDetails.CreatePresentation(mod);
        if (details is null)
        {
            SetStatus(T("当前版本的插件详情暂不可用。"), RuntimeStatusSeverity.Warning);
            return;
        }

        await Context.Dialogs.ShowPluginDetailsAsync(details).ConfigureAwait(true);
    }

    private async Task ImportAsync()
    {
        if (!EnsureCanModify())
            return;
        var paths = await Context.Dialogs.PickFilesAsync(
            T("选择 Frosty MOD"), "Frosty MOD", ".fbmod").ConfigureAwait(true);
        if (paths.Count == 0)
            return;
        var fbmodPaths = paths
            .Where(path => string.Equals(Path.GetExtension(path), ".fbmod", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (fbmodPaths.Length == 0)
        {
            SetStatus(T("所选文件不是 .fbmod，已跳过。"), RuntimeStatusSeverity.Warning);
            return;
        }

        IsBusy = true;
        SetStatus(T("正在导入 MOD…"), RuntimeStatusSeverity.Info);
        try
        {
            var result = await Task.Run(() => Context.Mods.Import(fbmodPaths)).ConfigureAwait(true);
            if (result.Added == 0)
                SetStatus(T("没有导入新的 MOD；重复或无效文件已跳过。"), RuntimeStatusSeverity.Warning);
            else if (result.Skipped > 0)
                SetStatus(F("已导入 {0} 个 MOD，跳过 {1} 个重复或无效文件。", result.Added, result.Skipped),
                    RuntimeStatusSeverity.Warning);
            else
                SetStatus(F("已导入 {0} 个 MOD。", result.Added), RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAsync()
    {
        if (!EnsureCanModify())
            return;
        IsBusy = true;
        SetStatus(T("正在刷新插件目录…"), RuntimeStatusSeverity.Info);
        try
        {
            var cleanupFailed = false;
            foreach (var id in _pendingCleanupIds.ToArray())
            {
                try
                {
                    Context.ModBuilder.RemoveInstalledDataForMod(id);
                    _pendingCleanupIds.Remove(id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    cleanupFailed = true;
                    Context.Log.Error("Could not remove installed MOD data during refresh retry: " +
                                      ex.GetType().Name);
                }
            }

            var result = await Task.Run(() => Context.Mods.RefreshFromDirectory()).ConfigureAwait(true);
            foreach (var id in result.RemovedInstalledIds)
            {
                try
                {
                    Context.ModBuilder.RemoveInstalledDataForMod(id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    cleanupFailed = true;
                    _pendingCleanupIds.Add(id);
                    Context.Log.Error("Could not remove installed MOD data during refresh: " + ex.GetType().Name);
                }
            }

            if (cleanupFailed)
                SetStatus(T("插件目录已刷新，但部分已安装数据未能清理，请重试。"), RuntimeStatusSeverity.Warning);
            else if (result.Added + result.Updated + result.Removed == 0)
                SetStatus(T("插件目录已刷新，没有变化。"), RuntimeStatusSeverity.Info);
            else
                SetStatus(F("已刷新插件目录：新增 {0} 个，更新 {1} 个，移除 {2} 个。",
                        result.Added, result.Updated, result.Removed),
                    RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> SaveChangesAsync()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return false;
        }
        if (Context.ModBuilder.IsBuilding)
        {
            ShowBlocked(T("正在安装 MOD 数据，请等待完成。"));
            return false;
        }
        var mods = Context.Mods.Mods;
        var toInstall = GetDesiredInstallSet(mods);
        var validation = ValidateInstallSet(toInstall);
        if (validation.HasErrors)
        {
            SetStatus(T("安装前检查发现必须处理的问题，请先处理后再保存。"),
                RuntimeStatusSeverity.Error);
            return false;
        }

        if (toInstall.Length > 0)
        {
            if (validation.RequiresConfirmation &&
                !await ConfirmInstallRisksAsync(validation).ConfigureAwait(true))
            {
                return false;
            }
            return await InstallAsync(toInstall).ConfigureAwait(true);
        }

        if (!Context.ModBuilder.HasActiveBuild)
        {
            SetStatus(T("没有需要保存的修改。"), RuntimeStatusSeverity.Info);
            return true;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("保存修改"),
                T("当前没有启用任何插件。保存后将停用当前已安装的 MOD，启动游戏不再加载 MOD 数据。"),
                T("保存修改"), T("取消")).ConfigureAwait(true))
            return false;

        try
        {
            SuppressModsChangedRefresh(() =>
            {
                Context.ModBuilder.ClearActiveBuild();
                Context.Mods.CommitPendingChanges();
            });
            SetStatus(T("已保存修改，并停用当前已安装的 MOD。"), RuntimeStatusSeverity.Success);
            RefreshItems();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            return false;
        }
    }

    private async Task<bool> ConfirmInstallRisksAsync(ModInstallValidationResult validation)
    {
        var risks = validation.Issues
            .Where(issue => issue.Severity == ModInstallIssueSeverity.Risk)
            .ToArray();
        if (risks.Length == 0)
            return true;

        var message = F(
            "安装前检查发现 {0} 个风险项。继续安装可能导致 MOD 冲突、依赖缺失或加载顺序异常。\n\n{1}\n\n点击“了解风险并安装”将继续保存并安装；点击“取消”不会修改当前配置。",
            risks.Length,
            string.Join("\n", risks.Select(issue => "• " + BuildInstallIssueText(issue))));
        return await Context.Dialogs.ConfirmAsync(
            T("安装风险确认"),
            message,
            T("了解风险并安装"),
            T("取消"),
            dangerous: true,
            defaultCancel: true).ConfigureAwait(true);
    }

    private async Task<bool> InstallAsync(IReadOnlyList<InstalledMod> toInstall)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return false;
        }
        if (Context.ModBuilder.IsBuilding)
        {
            ShowBlocked(T("正在安装 MOD 数据，请等待完成。"));
            return false;
        }
        var validation = ValidateInstallSet(toInstall);
        if (validation.HasErrors)
        {
            SetStatus(T("安装前检查发现必须处理的问题，请先处理后再保存。"),
                RuntimeStatusSeverity.Error);
            return false;
        }
        if (toInstall.Count == 0)
        {
            SetStatus(T("没有需要保存的修改。"), RuntimeStatusSeverity.Info);
            return true;
        }

        var selectedLocal = toInstall.Where(mod => !mod.Installed).ToArray();
        var duplicateVersion = toInstall
            .GroupBy(mod => StandardIdentity(mod), StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateVersion is not null)
        {
            SetStatus(T("同一插件只能安装一个版本，请先在旧版本上应用更新或卸载旧版本。"),
                RuntimeStatusSeverity.Warning);
            return false;
        }

        var gamePath = BfvLocator.FindInstalled(Context.Settings.BfvPath);
        if (gamePath is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("安装 MOD"),
                T("找不到 BFV 游戏目录。请先在“设置与诊断”中选择 bfv.exe。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return false;
        }

        Context.Settings.BfvPath = gamePath;
        Context.SaveSettings();
        IsBusy = true;
        SetStatus(T("正在安装所选 MOD…"), RuntimeStatusSeverity.Info);
        try
        {
            var steps = ModBuildSteps.All
                .Select(step => new OperationStepDefinition(step.Id, T(step.Label)))
                .ToArray();
            await Context.Dialogs.RunCancellableProgressAsync(
                T("正在安装所选 MOD"),
                T("正在校验 MOD 与游戏资源…"),
                steps,
                async (progress, cancelToken) =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                        Context.Lifetime, cancelToken);
                    return await Context.ModBuilder.BuildAsync(gamePath, toInstall, linked.Token, progress)
                        .ConfigureAwait(false);
                }).ConfigureAwait(true);
            SuppressModsChangedRefresh(() =>
            {
                if (selectedLocal.Length > 0)
                {
                    Context.Mods.MarkInstalled(selectedLocal.Select(mod => mod.Id).ToArray());
                    foreach (var mod in selectedLocal)
                        _pendingLocalIds.RemoveAll(id =>
                            string.Equals(id, mod.Id, StringComparison.Ordinal));
                    PersistInstalledOrderFromQueue();
                }
                else
                {
                    Context.Mods.CommitPendingChanges();
                }
            });
            SetStatus(F("已安装并启用 {0} 个插件。", toInstall.Count), RuntimeStatusSeverity.Success);
            RefreshItems();
            return true;
        }
        catch (OperationCanceledException)
        {
            SetStatus(T("已取消安装，并清理了本次未完成的数据。"), RuntimeStatusSeverity.Warning);
            RefreshItems();
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Context.Log.Error("MOD installation failed: " + ex.GetType().Name);
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenModsFolderAsync()
    {
        try
        {
            Directory.CreateDirectory(Context.Paths.ModsDirectory);
            await Context.Dialogs.OpenPathAsync(Context.Paths.ModsDirectory).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(T("无法打开插件目录。"), RuntimeStatusSeverity.Error);
        }
    }

    private bool Toggle(string id, bool enabled)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return false;
        }
        var mod = Context.Mods.Mods.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.Ordinal));
        if (mod is not null && !mod.Installed)
        {
            if (enabled)
            {
                if (!_pendingLocalIds.Contains(id))
                    _pendingLocalIds.Add(id);
                if (!_queueOrder.Contains(id))
                    _queueOrder.Add(id);
            }
            else
            {
                RemovePendingLocal(id);
            }
            ClearStatus();
            RefreshItems();
            return true;
        }
        try
        {
            Context.Mods.SetEnabled(id, enabled);
            ClearStatus();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            return false;
        }
    }

    private void Move(string id, int offset)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        var index = _queueOrder.IndexOf(id);
        if (index < 0)
            return;
        var target = index + offset;
        if (target < 0 || target >= _queueOrder.Count)
            return;
        var reordered = _queueOrder.ToArray();
        (reordered[index], reordered[target]) = (reordered[target], reordered[index]);
        ApplyQueueOrder(reordered);
        ClearStatus();
        RefreshAfterOrderChange();
    }

    public void CommitDraggedOrder()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            RefreshItems();
            return;
        }

        try
        {
            ApplyQueueOrder(ManagedItems.Select(item => item.Id).ToArray());
            ClearStatus();
            RefreshAfterOrderChange();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
        }
    }

    private async Task UninstallAsync(string id)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        var mod = Context.Mods.Mods.FirstOrDefault(item => item.Id == id);
        if (mod is null)
            return;
        if (!mod.Installed)
        {
            RemovePendingLocal(id);
            ClearStatus();
            RefreshItems();
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("卸载插件"),
                F("从插件管理中卸载「{0}」？会删除 MOD 安装写入的文件，但保留插件目录中的原始文件。", mod.Name),
                T("卸载"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            SuppressModsChangedRefresh(() =>
            {
                Context.ModBuilder.RemoveInstalledDataForMod(mod.Id);
                Context.Mods.Uninstall(mod.Id);
            });
            RefreshItems();
            var remainingEnabled = Context.Mods.Mods.Count(item => item.Installed && item.Enabled);
            var needsRebuild = _activeBuildInfo is null && remainingEnabled > 0;
            _rebuildAfterUninstallPending = needsRebuild;
            SetStatus(F("已卸载 {0}，原始文件仍保留在插件目录中。", mod.Name),
                RuntimeStatusSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteAsync(string id)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        var mod = Context.Mods.Mods.FirstOrDefault(item => item.Id == id);
        if (mod is null)
            return;
        var isInstalled = mod.Installed || Context.ModBuilder.GetActiveBuildInfo()?.Mods.Any(
            built => string.Equals(built.Id, mod.Id, StringComparison.Ordinal)) == true;
        var message = isInstalled
            ? F("删除本地插件「{0}」？将删除插件目录中的原始文件，并同步卸载已安装的 MOD 数据。", mod.Name)
            : F("删除本地插件「{0}」？将删除插件目录中的原始文件。", mod.Name);
        if (!await Context.Dialogs.ConfirmAsync(T("删除插件"), message,
                T("删除"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            if (isInstalled)
                Context.ModBuilder.RemoveInstalledDataForMod(mod.Id);
            Context.Mods.Remove(mod.Id);
            RemovePendingLocal(mod.Id);
            SetStatus(F("已删除本地插件 {0}。", mod.Name), RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ApplyUpdateAsync(string id)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        var target = Context.Mods.Mods.FirstOrDefault(item => item.Id == id);
        if (target is null)
            return;
        var newer = Context.Mods.FindUpdate(target);
        if (newer is null)
            return;
        if (!await Context.Dialogs.ConfirmAsync(T("应用 MOD 更新"),
                F("用「{0}」的 {1} 版本替换当前 {2} 版本？启用状态和排序位置保持不变，随后需要重新安装。",
                    newer.Title, newer.Version, target.Version),
                T("应用更新"), T("取消")).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.ApplyUpdate(target.Id, newer.Id);
            SetStatus(F("已将「{0}」更新到 {1}。", newer.Title, newer.Version),
                RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool EnsureCanModify()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return false;
        }
        return true;
    }

    private bool CanEditNow(out string reason)
    {
        if (Context.ModBuilder.IsBuilding)
        {
            reason = T("正在安装 MOD 数据，请等待完成后再修改。");
            return false;
        }
        if (BfvLocator.FindRunning() is not null)
        {
            reason = T("BFV 正在运行，请完全退出游戏后再管理 MOD。");
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private async void ShowBlocked(string reason)
    {
        try
        {
            await Context.Dialogs.ShowMessageAsync(T("MOD 管理"), reason, UserMessageKind.Warning)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not show the MOD management warning: " + ex.Message);
        }
    }

    private void RemovePendingLocal(string id)
    {
        _pendingLocalIds.RemoveAll(candidate => string.Equals(candidate, id, StringComparison.Ordinal));
        _queueOrder.RemoveAll(candidate => string.Equals(candidate, id, StringComparison.Ordinal));
    }

    private void ApplyQueueOrder(IReadOnlyList<string> requested)
    {
        var mods = Context.Mods.Mods;
        var installed = mods.Where(mod => mod.Installed).ToArray();
        var installedIds = installed.Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        var pendingIds = _pendingLocalIds.ToHashSet(StringComparer.Ordinal);
        var validIds = new HashSet<string>(installedIds, StringComparer.Ordinal);
        validIds.UnionWith(pendingIds);

        var normalized = new List<string>(validIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in requested)
        {
            if (validIds.Contains(id) && seen.Add(id))
                normalized.Add(id);
        }
        foreach (var id in _queueOrder)
        {
            if (validIds.Contains(id) && seen.Add(id))
                normalized.Add(id);
        }
        foreach (var mod in mods)
        {
            if (validIds.Contains(mod.Id) && seen.Add(mod.Id))
                normalized.Add(mod.Id);
        }

        _queueOrder.Clear();
        _queueOrder.AddRange(normalized);
        _pendingLocalIds.Clear();
        _pendingLocalIds.AddRange(_queueOrder.Where(pendingIds.Contains));

        var desiredInstalled = _queueOrder.Where(installedIds.Contains).ToArray();
        var currentInstalled = installed.Select(mod => mod.Id).ToArray();
        if (desiredInstalled.Length == currentInstalled.Length &&
            !desiredInstalled.SequenceEqual(currentInstalled, StringComparer.Ordinal))
        {
            SuppressModsChangedRefresh(() => Context.Mods.Reorder(desiredInstalled));
        }
        _knownInstalledOrder.Clear();
        _knownInstalledOrder.AddRange(desiredInstalled);
    }

    private void PersistInstalledOrderFromQueue()
    {
        var installed = Context.Mods.Mods.Where(mod => mod.Installed).ToArray();
        var installedIds = installed.Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        var desired = _queueOrder
            .Where(installedIds.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        desired.AddRange(installed
            .Select(mod => mod.Id)
            .Where(id => !desired.Contains(id, StringComparer.Ordinal)));
        if (desired.Count != installed.Length)
            return;
        SuppressModsChangedRefresh(() =>
        {
            Context.Mods.Reorder(desired);
            Context.Mods.CommitPendingChanges();
        });
        _knownInstalledOrder.Clear();
        _knownInstalledOrder.AddRange(desired);
    }

    private void RefreshItems()
    {
        var mods = Context.Mods.Mods;
        var modsById = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        _detailSnapshots.Clear();
        foreach (var mod in mods)
            _detailSnapshots[mod.Id] = _modCatalogDetails.Find(mod);
        var detailIds = mods
            .Where(mod => _detailSnapshots[mod.Id] is not null)
            .Select(mod => mod.Id)
            .ToHashSet(StringComparer.Ordinal);
        _activeBuildInfo = Context.ModBuilder.GetActiveBuildInfo();
        var installed = mods.Where(mod => mod.Installed).ToArray();
        var installedIds = installed.Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        var localIds = mods.Where(mod => !mod.Installed).Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        _pendingLocalIds.RemoveAll(id => !localIds.Contains(id));
        var pendingIds = _pendingLocalIds.ToHashSet(StringComparer.Ordinal);
        var validQueueIds = new HashSet<string>(installedIds, StringComparer.Ordinal);
        validQueueIds.UnionWith(pendingIds);
        _queueOrder.RemoveAll(id => !validQueueIds.Contains(id));
        var serviceInstalledOrder = installed.Select(mod => mod.Id).ToList();
        var knownInstalled = _knownInstalledOrder
            .Where(installedIds.Contains)
            .ToList();
        if (!serviceInstalledOrder.SequenceEqual(knownInstalled, StringComparer.Ordinal))
        {
            _queueOrder.Clear();
            _queueOrder.AddRange(serviceInstalledOrder);
        }
        foreach (var mod in installed)
        {
            if (!_queueOrder.Contains(mod.Id))
                _queueOrder.Add(mod.Id);
        }
        foreach (var id in _pendingLocalIds)
        {
            if (!_queueOrder.Contains(id))
                _queueOrder.Add(id);
        }
        _knownInstalledOrder.Clear();
        _knownInstalledOrder.AddRange(serviceInstalledOrder);
        _pendingLocalIds.Clear();
        _pendingLocalIds.AddRange(_queueOrder.Where(pendingIds.Contains));
        _canManage = !_busy && !Context.ModBuilder.IsBuilding && BfvLocator.FindRunning() is null;

        var existingCatalog = CatalogItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var desiredCatalog = new List<CatalogModItemViewModel>(mods.Count);
        foreach (var mod in mods
                     .OrderBy(mod => ModTitleResolver.Resolve(mod, DetailFor(mod)),
                         StringComparer.OrdinalIgnoreCase)
                     .ThenBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!existingCatalog.TryGetValue(mod.Id, out var item))
            {
                item = new CatalogModItemViewModel(
                    mod.Id,
                    iconHash => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, iconHash),
                    OnSelectionChanged,
                    DeleteAsync,
                    () => !_busy && !Context.ModBuilder.IsBuilding,
                    ShowDetailsAsync,
                    HandleCommandError);
            }
            item.Update(
                mod,
                DetailFor(mod),
                Context.Mods.FindUpdate(mod),
                _canManage,
                _pendingLocalIds.Contains(mod.Id),
                detailIds.Contains(mod.Id));
            desiredCatalog.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(CatalogItems, desiredCatalog);
        ApplyCatalogFilter();

        var existingManaged = ManagedItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var desiredManaged = new List<ManagedModItemViewModel>(_queueOrder.Count);
        for (var index = 0; index < _queueOrder.Count; index++)
        {
            var id = _queueOrder[index];
            if (!modsById.TryGetValue(id, out var mod))
                continue;
            var isPending = pendingIds.Contains(id);
            if (!mod.Installed && !isPending)
                continue;
            if (!existingManaged.TryGetValue(mod.Id, out var item))
            {
                item = new ManagedModItemViewModel(
                    mod.Id,
                    iconHash => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, iconHash),
                    () => !_busy && !Context.ModBuilder.IsBuilding,
                    Toggle,
                    Move,
                    UninstallAsync,
                    ApplyUpdateAsync,
                    ShowDetailsAsync,
                    HandleCommandError);
            }
            item.Update(
                mod,
                index,
                _queueOrder.Count,
                isPending ? null : Context.Mods.FindUpdate(mod),
                _activeBuildInfo,
                detailIds.Contains(mod.Id),
                DetailFor(mod),
                isPending);
            desiredManaged.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(ManagedItems, desiredManaged);
        RefreshInstallState(modsById);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasVisibleCatalogItems));
        OnPropertyChanged(nameof(HasManagedItems));
        OnPropertyChanged(nameof(HasActiveBuild));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CatalogSummaryText));
        OnPropertyChanged(nameof(QueueOrderHint));
        OnPropertyChanged(nameof(ManagedSummaryText));
        OnPropertyChanged(nameof(HasUpdateNotice));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(IsBuilding));
        RefreshCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
        OpenModsFolderCommand.RaiseCanExecuteChanged();
    }

    private void RefreshInstallState(IReadOnlyDictionary<string, InstalledMod> modsById)
    {
        var enabledInstalled = _queueOrder
            .Where(id => modsById.TryGetValue(id, out var mod) && mod.Installed && mod.Enabled)
            .Select(id => modsById[id])
            .ToArray();
        if (_activeBuildInfo is not null || enabledInstalled.Length == 0)
            _rebuildAfterUninstallPending = false;
        var desiredInstall = GetDesiredInstallSet(Context.Mods.Mods);
        _queueInstallValidation = ValidateInstallSet(desiredInstall);
        var pendingCount = _pendingLocalIds.Count;
        var shownValidation = desiredInstall.Length > 0
            ? _queueInstallValidation
            : ModInstallValidationResult.Empty;
        var hasShownCheck = desiredInstall.Length > 0;
        _installCheckText = hasShownCheck ? BuildInstallCheckText(shownValidation) : string.Empty;
        _installCheckSeverity = shownValidation.HasErrors
            ? RuntimeStatusSeverity.Error
            : shownValidation.Issues.Count > 0
                ? RuntimeStatusSeverity.Warning
                : RuntimeStatusSeverity.Success;
        _pendingChangeCount = ModManagementState.CountManagedChanges(enabledInstalled, _activeBuildInfo);
        _canSaveChanges = (pendingCount > 0 || _pendingChangeCount > 0) &&
                          !_queueInstallValidation.HasErrors;
        _hasPendingBuildChanges = InstallDiffersFromActive(desiredInstall, _activeBuildInfo);
        OnPropertyChanged(nameof(HasPendingBuildChanges));
        OnPropertyChanged(nameof(InstallStateText));
        OnPropertyChanged(nameof(HasInstallStateText));
        OnPropertyChanged(nameof(InstallCheckText));
        OnPropertyChanged(nameof(InstallCheckSeverity));
        OnPropertyChanged(nameof(HasInstallCheckText));
        OnPropertyChanged(nameof(RequiresLeavePrompt));
        SaveChangesCommand.RaiseCanExecuteChanged();
    }

    private InstalledMod[] GetDesiredInstallSet(IReadOnlyList<InstalledMod> mods)
    {
        var pendingIds = _pendingLocalIds.ToHashSet(StringComparer.Ordinal);
        var modsById = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        return _queueOrder
            .Where(id => modsById.TryGetValue(id, out var mod) &&
                         (pendingIds.Contains(id) || (mod.Installed && mod.Enabled)))
            .Select(id => modsById[id])
            .ToArray();
    }

    private ModInstallValidationResult ValidateInstallSet(IReadOnlyList<InstalledMod> set) =>
        ModInstallValidator.Validate(set
            .Select(mod => new ModInstallQueueEntry(mod, DetailFor(mod)))
            .ToArray());

    private ModCatalogDetailSnapshot? DetailFor(InstalledMod mod) =>
        _detailSnapshots.TryGetValue(mod.Id, out var detail) ? detail : null;

    private void RefreshAfterOrderChange()
    {
        var mods = Context.Mods.Mods;
        var modsById = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var managedById = ManagedItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var desiredManaged = new List<ManagedModItemViewModel>(ManagedItems.Count);
        var included = new HashSet<ManagedModItemViewModel>();
        foreach (var id in _queueOrder)
        {
            if (!managedById.TryGetValue(id, out var item) || !included.Add(item))
                continue;
            desiredManaged.Add(item);
        }
        foreach (var item in ManagedItems)
        {
            if (included.Add(item))
                desiredManaged.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(ManagedItems, desiredManaged);
        for (var index = 0; index < ManagedItems.Count; index++)
            ManagedItems[index].UpdatePosition(index, ManagedItems.Count);
        RefreshInstallState(modsById);
    }

    private void ApplyCatalogFilter()
    {
        var query = _catalogQuery.Trim();
        if (query.Length == 0)
        {
            ObservableCollectionReconciler.Reconcile(VisibleCatalogItems, CatalogItems.ToList());
        }
        else
        {
            var matchingIds = Context.Mods.Mods
                .Where(mod => LocalModSearch.Matches(mod, query))
                .Select(mod => mod.Id)
                .ToHashSet(StringComparer.Ordinal);
            var visible = CatalogItems
                .Where(item => matchingIds.Contains(item.Id))
                .ToList();
            ObservableCollectionReconciler.Reconcile(VisibleCatalogItems, visible);
        }

        OnPropertyChanged(nameof(HasVisibleCatalogItems));
        OnPropertyChanged(nameof(ShowCatalogNoMatches));
        OnPropertyChanged(nameof(HasCatalogQuery));
        OnPropertyChanged(nameof(CatalogSearchSummary));
    }

    private void OnSelectionChanged(string id, bool selected)
    {
        var mod = Context.Mods.Mods.FirstOrDefault(item => item.Id == id);
        if (mod is null || mod.Installed || !_canManage)
        {
            RemovePendingLocal(id);
            RefreshItems();
            return;
        }
        if (selected)
        {
            if (!_pendingLocalIds.Contains(id))
                _pendingLocalIds.Add(id);
            if (!_queueOrder.Contains(id))
                _queueOrder.Add(id);
        }
        else
        {
            RemovePendingLocal(id);
        }
        ClearStatus();
        RefreshItems();
    }

    private string BuildInstallCheckText(ModInstallValidationResult result)
    {
        if (result.Issues.Count == 0)
            return T("安装前检查通过。");

        var lines = new List<string>();
        var errors = result.Issues
            .Where(issue => issue.Severity == ModInstallIssueSeverity.Error)
            .ToArray();
        if (errors.Length > 0)
        {
            lines.Add(F("发现 {0} 个必须处理的问题：", errors.Length));
            lines.AddRange(errors.Select(issue => "• " + BuildInstallIssueText(issue)));
        }

        var risks = result.Issues
            .Where(issue => issue.Severity == ModInstallIssueSeverity.Risk)
            .ToArray();
        if (risks.Length > 0)
        {
            lines.Add(F("发现 {0} 个需要确认的风险项：", risks.Length));
            lines.AddRange(risks.Select(issue => "• " + BuildInstallIssueText(issue)));
        }

        if (result.WarningCount > 0)
            lines.Add(F("有 {0} 个提醒：", result.WarningCount));
        var metadataWarnings = result.Issues
            .Where(issue => issue.Kind == ModInstallIssueKind.MetadataUnavailable)
            .ToArray();
        if (metadataWarnings.Length > 0)
        {
            var titles = metadataWarnings
                .Select(issue => issue.ModTitle)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            lines.Add("• " + F(
                "以下 {0} 个插件缺少插件库依赖资料，无法检测其冲突、依赖和加载顺序：{1}",
                titles.Length,
                string.Join(", ", titles)));
        }
        lines.AddRange(result.Issues
            .Where(issue => issue.Severity == ModInstallIssueSeverity.Warning &&
                            issue.Kind != ModInstallIssueKind.MetadataUnavailable)
            .Select(issue => "• " + BuildInstallIssueText(issue)));
        return string.Join("\n", lines);
    }

    private string BuildInstallIssueText(ModInstallIssue issue)
    {
        var related = RelatedIssueName(issue);
        return issue.Kind switch
        {
            ModInstallIssueKind.MetadataUnavailable =>
                F("「{0}」缺少插件库依赖资料，无法检测其冲突、依赖和加载顺序。", issue.ModTitle),
            ModInstallIssueKind.MetadataInvalid =>
                F("「{0}」的依赖或顺序资料无效，无法检查与「{1}」的关系（版本要求：{2}）。",
                    issue.ModTitle, related, issue.VersionRange),
            ModInstallIssueKind.DuplicateFile =>
                F("「{0}」与「{1}」使用相同文件名，不能同时安装。", issue.ModTitle, related),
            ModInstallIssueKind.DuplicateIdentity =>
                F("同一插件只能安装一个版本：「{0}」与「{1}」冲突，请移出一个。",
                    issue.ModTitle, related),
            ModInstallIssueKind.MissingDependency =>
                F("「{0}」依赖「{1}」（版本要求：{2}），当前安装队列中未包含该插件。",
                    issue.ModTitle, related, issue.VersionRange),
            ModInstallIssueKind.DependencyVersionMismatch =>
                F("「{0}」需要「{1}」的版本 {2}，但当前队列中的版本为 {3}。",
                    issue.ModTitle, related, issue.VersionRange, issue.ActualVersion),
            ModInstallIssueKind.Incompatible =>
                string.IsNullOrWhiteSpace(issue.Reason?.Resolve(LauncherLocalization.CurrentLanguage))
                    ? F("「{0}」与「{1}」不兼容。", issue.ModTitle, related)
                    : F("「{0}」与「{1}」不兼容：{2}",
                        issue.ModTitle, related, issue.Reason!.Resolve(LauncherLocalization.CurrentLanguage)),
            ModInstallIssueKind.LoadAfterViolation =>
                F("「{0}」必须在「{1}」之后加载，当前顺序不符合要求。", issue.ModTitle, related),
            ModInstallIssueKind.LoadBeforeViolation =>
                F("「{0}」必须在「{1}」之前加载，当前顺序不符合要求。", issue.ModTitle, related),
            _ => F("「{0}」的安装前检查未通过。", issue.ModTitle)
        };
    }

    private static string RelatedIssueName(ModInstallIssue issue)
    {
        if (!string.IsNullOrWhiteSpace(issue.RelatedModTitle))
            return issue.RelatedModTitle;
        if (issue.RelatedCatalogName is not null)
            return issue.RelatedCatalogName.Resolve(LauncherLocalization.CurrentLanguage);
        return string.IsNullOrWhiteSpace(issue.RelatedModId) ? "—" : issue.RelatedModId;
    }

    private static string TitleOrName(InstalledMod mod) =>
        string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;

    private static string StandardIdentity(InstalledMod mod) =>
        TitleOrName(mod).Trim().ToUpperInvariant() + "|" + (mod.Author ?? string.Empty).Trim().ToUpperInvariant();

    private static bool InstallDiffersFromActive(
        IReadOnlyList<InstalledMod> desired,
        ModActiveBuildInfo? active)
    {
        if (active is null)
            return desired.Count > 0;
        if (desired.Count != active.Mods.Count)
            return true;
        for (var index = 0; index < desired.Count; index++)
        {
            if (!string.Equals(desired[index].Id, active.Mods[index].Id, StringComparison.Ordinal) ||
                !string.Equals(desired[index].Sha256, active.Mods[index].Sha256, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void OnModsChanged(object? sender, EventArgs e)
    {
        if (_suppressModsChangedRefresh > 0)
            return;
        Context.Dispatcher.Post(RefreshItems);
    }

    private void SuppressModsChangedRefresh(Action action)
    {
        _suppressModsChangedRefresh++;
        try
        {
            action();
        }
        finally
        {
            _suppressModsChangedRefresh--;
        }
    }

    private void SetStatus(string message, RuntimeStatusSeverity severity = RuntimeStatusSeverity.Neutral)
    {
        _statusMessage = message;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(HasStatusMessage));
    }

    private void ClearStatus()
    {
        if (string.IsNullOrEmpty(_statusMessage) && _statusSeverity == RuntimeStatusSeverity.Neutral)
            return;
        _statusMessage = string.Empty;
        _statusSeverity = RuntimeStatusSeverity.Neutral;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(HasStatusMessage));
    }

    private void HandleCommandError(Exception ex)
    {
        Context.Log.Error("MOD management command failed: " + ex.GetType().Name);
        SetStatus(T("操作失败，请检查 MOD 文件后重试。"), RuntimeStatusSeverity.Error);
    }

    protected override void RefreshLocalization()
    {
        RefreshItems();
    }

    public override void Dispose()
    {
        Context.Mods.Changed -= OnModsChanged;
        Context.ModBuilder.Changed -= OnModsChanged;
        base.Dispose();
    }
}
