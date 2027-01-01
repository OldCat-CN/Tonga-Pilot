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
    public AsyncRelayCommand DeleteCommand { get; }
    public AsyncRelayCommand ShowDetailsCommand { get; }

    public void Update(
        InstalledMod mod,
        InstalledMod? update,
        bool canManage,
        bool selected,
        bool canShowDetails)
    {
        var title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        Title = title;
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
/// One local plugin waiting in the session-only install queue. Its order and
/// membership are controlled by the left selection and the queue reorder
/// actions; it becomes an installed managed plugin only after Install succeeds.
/// </summary>
public sealed class PendingInstallItemViewModel : ObservableObject
{
    private readonly Func<string, Task<ImageSource?>> _loadIcon;
    private ImageSource? _icon;
    private string _iconHash = string.Empty;
    private int _iconRequest;
    private string _title = string.Empty;
    private string _versionText = string.Empty;
    private string _metadataText = string.Empty;
    private string _stateText = string.Empty;
    private bool _canMoveUp;
    private bool _canMoveDown;

    public PendingInstallItemViewModel(
        string id,
        Func<string, Task<ImageSource?>> loadIcon,
        Func<bool> canEdit,
        Action<string, int> move,
        Action<string> remove)
    {
        Id = id;
        _loadIcon = loadIcon;
        MoveUpCommand = new RelayCommand(() => move(Id, -1), () => canEdit() && CanMoveUp);
        MoveDownCommand = new RelayCommand(() => move(Id, 1), () => canEdit() && CanMoveDown);
        RemoveCommand = new RelayCommand(() => remove(Id), canEdit);
    }

    public string Id { get; }
    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public string VersionText { get => _versionText; private set => SetProperty(ref _versionText, value); }
    public string MetadataText { get => _metadataText; private set => SetProperty(ref _metadataText, value); }
    public string StateText { get => _stateText; private set => SetProperty(ref _stateText, value); }
    public bool CanMoveUp { get => _canMoveUp; private set => SetProperty(ref _canMoveUp, value); }
    public bool CanMoveDown { get => _canMoveDown; private set => SetProperty(ref _canMoveDown, value); }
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
    public string DragHandleLabel => LauncherLocalization.T("拖动调整安装顺序");
    public string MoveUpLabel => LauncherLocalization.T("上移");
    public string MoveDownLabel => LauncherLocalization.T("下移");
    public string RemoveLabel => LauncherLocalization.T("移出队列");
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public RelayCommand RemoveCommand { get; }

    public void Update(InstalledMod mod, int index, int count)
    {
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        VersionText = CatalogModItemViewModel.FormatVersion(mod.Version);
        MetadataText = CatalogModItemViewModel.BuildMetadata(mod);
        StateText = LauncherLocalization.T("等待安装");
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        UpdateIcon(mod.IconHash);
        OnPropertyChanged(nameof(DragHandleLabel));
        OnPropertyChanged(nameof(MoveUpLabel));
        OnPropertyChanged(nameof(MoveDownLabel));
        OnPropertyChanged(nameof(RemoveLabel));
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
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
    private bool _canMoveUp;
    private bool _canMoveDown;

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
    public bool CanMoveUp { get => _canMoveUp; private set => SetProperty(ref _canMoveUp, value); }
    public bool CanMoveDown { get => _canMoveDown; private set => SetProperty(ref _canMoveDown, value); }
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
    public string SelectionLabel => LauncherLocalization.T("启用");
    public string DragHandleLabel => LauncherLocalization.T("拖动调整顺序");
    public string MoveUpLabel => LauncherLocalization.T("上移");
    public string MoveDownLabel => LauncherLocalization.T("下移");
    public string UninstallLabel => LauncherLocalization.T("卸载");
    public string ApplyUpdateLabel => LauncherLocalization.T("应用更新");
    public string ShowDetailsLabel => LauncherLocalization.T("查看插件详情");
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
        bool canShowDetails)
    {
        _enabled = mod.Enabled;
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        VersionText = CatalogModItemViewModel.FormatVersion(mod.Version);
        MetadataText = CatalogModItemViewModel.BuildMetadata(mod);
        HasUpdate = update is not null;
        UpdateText = update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;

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

        UpdateIcon(mod.IconHash);
        CanShowDetails = canShowDetails;
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(CardOpacity));
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(DragHandleLabel));
        OnPropertyChanged(nameof(MoveUpLabel));
        OnPropertyChanged(nameof(MoveDownLabel));
        OnPropertyChanged(nameof(UninstallLabel));
        OnPropertyChanged(nameof(ApplyUpdateLabel));
        OnPropertyChanged(nameof(ShowDetailsLabel));
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        UninstallCommand.RaiseCanExecuteChanged();
        ApplyUpdateCommand.RaiseCanExecuteChanged();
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
    private bool _canInstall;
    private int _pendingChangeCount;
    private string _catalogQuery = string.Empty;
    private readonly List<string> _pendingLocalIds = new();
    private readonly HashSet<string> _pendingCleanupIds = new(StringComparer.Ordinal);
    private readonly ModCatalogDetailService _modCatalogDetails;
    private ModInstallValidationResult _pendingInstallValidation = ModInstallValidationResult.Empty;
    private ModInstallValidationResult _managedInstallValidation = ModInstallValidationResult.Empty;
    private string _installCheckText = string.Empty;
    private RuntimeStatusSeverity _installCheckSeverity = RuntimeStatusSeverity.Neutral;

    public ModsViewModel(LauncherContext context)
        : base(context, PageIds.Mods, "MOD 管理", isFeaturePage: false)
    {
        _modCatalogDetails = new ModCatalogDetailService(Context.Paths);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy, HandleCommandError);
        OpenModsFolderCommand = new AsyncRelayCommand(OpenModsFolderAsync, () => !IsBusy, HandleCommandError);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy && !Context.ModBuilder.IsBuilding, HandleCommandError);
        InstallCommand = new AsyncRelayCommand(
            () => InstallAsync(includeSelectedLocal: true),
            () => !IsBusy && !Context.ModBuilder.IsBuilding && _canInstall,
            HandleCommandError);
        SaveChangesCommand = new AsyncRelayCommand(
            SaveChangesAsync,
            () => !IsBusy && !Context.ModBuilder.IsBuilding && _pendingChangeCount > 0 &&
                  !_managedInstallValidation.HasErrors,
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
    public ObservableCollection<PendingInstallItemViewModel> PendingItems { get; } = new();
    public ObservableCollection<ManagedModItemViewModel> ManagedItems { get; } = new();
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand OpenModsFolderCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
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
    public bool HasPendingItems => PendingItems.Count > 0;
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
    public string EmptyManagementText => T("还没有已安装的插件。请在左侧勾选插件，在右侧待安装队列中确认顺序后点击“安装”。");
    public string CatalogSummaryText => F("本地 {0} 个", Context.Mods.GetSummary().Installed);
    public string ManagedSummaryText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            var installed = _activeBuildInfo?.Mods.Count ?? 0;
            return F("已启用 {0} 个 · 已安装 {1} 个", summary.Enabled, installed);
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
    public string PendingSectionLabel => F("待安装队列 · {0} 个", PendingItems.Count);
    public string PendingHint => T("队列按此顺序追加到已启用插件之后安装；可拖动或使用箭头调整顺序。");
    public string ImportLabel => T("导入");
    public string OpenFolderLabel => T("打开插件目录");
    public string RefreshLabel => T("刷新");
    public string MoveUpLabel => T("上移");
    public string MoveDownLabel => T("下移");
    public string UninstallLabel => T("卸载");
    public string ApplyUpdateLabel => T("应用更新");
    public string InstallLabel => T("安装");
    public string SaveChangesLabel => T("保存修改");
    public string OpenCatalogLabel => T("浏览模组库");
    public string DragHandleLabel => T("拖动调整顺序");
    public string DragPendingHandleLabel => T("拖动调整安装顺序");
    public string InstallCheckText => _installCheckText;
    public RuntimeStatusSeverity InstallCheckSeverity => _installCheckSeverity;
    public bool HasInstallCheckText => !string.IsNullOrWhiteSpace(_installCheckText);
    public string OrderHint => T("左侧勾选后插件进入右侧待安装队列；调整队列顺序并确认检查通过后点击“安装”。已安装插件的启用和排序修改仍由“保存修改”应用。");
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
            if (HasActiveBuild && _activeBuildInfo is null)
                return T("已安装记录异常，请重新安装或卸载插件。");
            if (_pendingLocalIds.Count > 0)
            {
                return _pendingInstallValidation.HasErrors
                    ? F("待安装队列有 {0} 个插件；请先处理安装前检查发现的问题。", _pendingLocalIds.Count)
                    : F("待安装队列有 {0} 个插件；确认顺序后点击“安装”。", _pendingLocalIds.Count);
            }
            if (_activeBuildInfo is not null && _pendingChangeCount > 0)
                return F("有 {0} 项切换或排序尚未保存；点击“保存修改”后生效。", _pendingChangeCount);
            if (_activeBuildInfo is not null &&
                !Context.Mods.Mods.Any(mod => mod.Installed && mod.Enabled))
                return T("未启用任何插件；点击“保存修改”可停止加载当前已安装数据。");
            if (_activeBuildInfo is null)
            {
                var enabled = Context.Mods.Mods.Count(mod => mod.Installed && mod.Enabled);
                return enabled > 0
                    ? F("有 {0} 个插件已启用，尚未安装。", enabled)
                    : T("尚未启用插件。");
            }
            return T("启用列表与已安装版本一致。");
        }
    }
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

    private async Task InstallAsync(bool includeSelectedLocal)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (Context.ModBuilder.IsBuilding)
        {
            ShowBlocked(T("正在安装 MOD 数据，请等待完成。"));
            return;
        }
        var validation = includeSelectedLocal
            ? _pendingInstallValidation
            : _managedInstallValidation;
        if (validation.HasErrors)
        {
            SetStatus(T("安装前检查未通过，请先处理列出的冲突、依赖或加载顺序问题。"),
                RuntimeStatusSeverity.Error);
            return;
        }

        var mods = Context.Mods.Mods;
        var selectedLocal = includeSelectedLocal
            ? GetSelectedLocalMods(mods)
            : Array.Empty<InstalledMod>();
        var enabledInstalled = mods.Where(mod => mod.Installed && mod.Enabled).ToArray();
        var toInstall = enabledInstalled.Concat(selectedLocal).ToArray();
        if (toInstall.Length == 0)
        {
            SetStatus(T("请至少启用或选中一个插件后再安装。"), RuntimeStatusSeverity.Warning);
            return;
        }
        var duplicateVersion = toInstall
            .GroupBy(mod => StandardIdentity(mod), StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateVersion is not null)
        {
            SetStatus(T("同一插件只能安装一个版本，请先在旧版本上应用更新或卸载旧版本。"),
                RuntimeStatusSeverity.Warning);
            return;
        }

        var gamePath = BfvLocator.FindInstalled(Context.Settings.BfvPath);
        if (gamePath is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("安装 MOD"),
                T("找不到 BFV 游戏目录。请先在“设置与诊断”中选择 bfv.exe。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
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
            if (selectedLocal.Length > 0)
                Context.Mods.MarkInstalled(selectedLocal.Select(mod => mod.Id).ToArray());
            else
                Context.Mods.CommitPendingChanges();
            foreach (var mod in selectedLocal)
                _pendingLocalIds.Remove(mod.Id);
            SetStatus(F("已安装并启用 {0} 个插件。", toInstall.Length), RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (OperationCanceledException)
        {
            SetStatus(T("已取消安装，并清理了本次未完成的数据。"), RuntimeStatusSeverity.Warning);
            RefreshItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveChangesAsync()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (Context.ModBuilder.IsBuilding)
        {
            ShowBlocked(T("正在安装 MOD 数据，请等待完成。"));
            return;
        }

        var mods = Context.Mods.Mods;
        var enabledInstalled = mods.Where(mod => mod.Installed && mod.Enabled).ToArray();
        if (enabledInstalled.Length > 0)
        {
            await InstallAsync(includeSelectedLocal: false).ConfigureAwait(true);
            return;
        }
        if (!Context.ModBuilder.HasActiveBuild)
        {
            SetStatus(T("没有需要保存的修改。"), RuntimeStatusSeverity.Info);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("保存修改"),
                T("当前没有启用任何插件。保存后将停用当前已安装的 MOD，启动游戏不再加载 MOD 数据。"),
                T("保存修改"), T("取消")).ConfigureAwait(true))
            return;

        try
        {
            Context.ModBuilder.ClearActiveBuild();
            Context.Mods.CommitPendingChanges();
            SetStatus(T("已保存修改，并停用当前已安装的 MOD。"), RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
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
        try
        {
            Context.Mods.SetEnabled(id, enabled);
            SetStatus(enabled
                ? T("已启用插件；点击“保存修改”后生效。")
                : T("已停用插件；点击“保存修改”后生效。"));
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
        try
        {
            Context.Mods.Move(id, offset);
            SetStatus(T("插件顺序已更新；点击“保存修改”后生效。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
        }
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
            Context.Mods.Reorder(ManagedItems.Select(item => item.Id).ToArray());
            SetStatus(T("插件顺序已更新；点击“保存修改”后生效。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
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
        if (!await Context.Dialogs.ConfirmAsync(T("卸载插件"),
                F("从插件管理中卸载「{0}」？会删除 MOD 安装写入的文件，但保留插件目录中的原始文件。", mod.Name),
                T("卸载"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.ModBuilder.RemoveInstalledDataForMod(mod.Id);
            Context.Mods.Uninstall(mod.Id);
            SetStatus(F("已卸载 {0}，原始文件仍保留在插件目录中。", mod.Name),
                RuntimeStatusSeverity.Success);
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
            _pendingLocalIds.Remove(mod.Id);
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
            SetStatus(F("已将「{0}」更新到 {1}；点击“保存修改”后生效。", newer.Title, newer.Version),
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

    private void RefreshItems()
    {
        var mods = Context.Mods.Mods;
        var modsById = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var detailLookup = new Dictionary<string, ModCatalogDetailSnapshot?>(StringComparer.Ordinal);
        ModCatalogDetailSnapshot? DetailOf(InstalledMod mod)
        {
            if (!detailLookup.TryGetValue(mod.Id, out var detail))
            {
                detail = _modCatalogDetails.Find(mod);
                detailLookup[mod.Id] = detail;
            }
            return detail;
        }
        var detailIds = mods
            .Where(mod => DetailOf(mod) is not null)
            .Select(mod => mod.Id)
            .ToHashSet(StringComparer.Ordinal);
        _activeBuildInfo = Context.ModBuilder.GetActiveBuildInfo();
        var localIds = mods.Where(mod => !mod.Installed).Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        _pendingLocalIds.RemoveAll(id => !localIds.Contains(id));
        var pendingMods = _pendingLocalIds
            .Where(modsById.ContainsKey)
            .Select(id => modsById[id])
            .Where(mod => !mod.Installed)
            .ToArray();
        _canManage = !_busy && !Context.ModBuilder.IsBuilding && BfvLocator.FindRunning() is null;

        var existingCatalog = CatalogItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var desiredCatalog = new List<CatalogModItemViewModel>(mods.Count);
        foreach (var mod in mods
                     .OrderBy(TitleOrName, StringComparer.OrdinalIgnoreCase)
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
                Context.Mods.FindUpdate(mod),
                _canManage,
                _pendingLocalIds.Contains(mod.Id),
                detailIds.Contains(mod.Id));
            desiredCatalog.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(CatalogItems, desiredCatalog);
        ApplyCatalogFilter();

        var existingPending = PendingItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var desiredPending = new List<PendingInstallItemViewModel>(pendingMods.Length);
        for (var index = 0; index < pendingMods.Length; index++)
        {
            var mod = pendingMods[index];
            if (!existingPending.TryGetValue(mod.Id, out var item))
            {
                item = new PendingInstallItemViewModel(
                    mod.Id,
                    iconHash => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, iconHash),
                    () => !_busy && !Context.ModBuilder.IsBuilding,
                    MovePending,
                    RemovePendingItem);
            }
            item.Update(mod, index, pendingMods.Length);
            desiredPending.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(PendingItems, desiredPending);

        var existingManaged = ManagedItems.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var installed = mods.Where(mod => mod.Installed).ToArray();
        var desiredManaged = new List<ManagedModItemViewModel>(installed.Length);
        for (var index = 0; index < installed.Length; index++)
        {
            var mod = installed[index];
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
                installed.Length,
                Context.Mods.FindUpdate(mod),
                _activeBuildInfo,
                detailIds.Contains(mod.Id));
            desiredManaged.Add(item);
        }
        ObservableCollectionReconciler.Reconcile(ManagedItems, desiredManaged);

        var enabledInstalled = installed.Where(mod => mod.Enabled).ToArray();
        var desiredInstall = enabledInstalled.Concat(pendingMods).ToArray();
        ModInstallValidationResult ValidateSet(IReadOnlyList<InstalledMod> set) =>
            ModInstallValidator.Validate(set
                .Select(mod => new ModInstallQueueEntry(mod, DetailOf(mod)))
                .ToArray());
        _pendingInstallValidation = ValidateSet(desiredInstall);
        _managedInstallValidation = ValidateSet(enabledInstalled);
        var shownValidation = pendingMods.Length > 0
            ? _pendingInstallValidation
            : enabledInstalled.Length > 0
                ? _managedInstallValidation
                : ModInstallValidationResult.Empty;
        var hasShownCheck = pendingMods.Length > 0 || enabledInstalled.Length > 0;
        _installCheckText = hasShownCheck ? BuildInstallCheckText(shownValidation) : string.Empty;
        _installCheckSeverity = shownValidation.HasErrors
            ? RuntimeStatusSeverity.Error
            : shownValidation.Issues.Count > 0
                ? RuntimeStatusSeverity.Warning
                : RuntimeStatusSeverity.Success;
        _pendingChangeCount = CountManagedChanges(enabledInstalled, _activeBuildInfo);
        _canInstall = pendingMods.Length > 0 && !_pendingInstallValidation.HasErrors;
        _hasPendingBuildChanges = InstallDiffersFromActive(desiredInstall, _activeBuildInfo);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasVisibleCatalogItems));
        OnPropertyChanged(nameof(HasPendingItems));
        OnPropertyChanged(nameof(HasManagedItems));
        OnPropertyChanged(nameof(HasActiveBuild));
        OnPropertyChanged(nameof(HasPendingBuildChanges));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CatalogSummaryText));
        OnPropertyChanged(nameof(PendingSectionLabel));
        OnPropertyChanged(nameof(PendingHint));
        OnPropertyChanged(nameof(DragPendingHandleLabel));
        OnPropertyChanged(nameof(ManagedSummaryText));
        OnPropertyChanged(nameof(HasUpdateNotice));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(InstallStateText));
        OnPropertyChanged(nameof(InstallCheckText));
        OnPropertyChanged(nameof(InstallCheckSeverity));
        OnPropertyChanged(nameof(HasInstallCheckText));
        OnPropertyChanged(nameof(IsBuilding));
        InstallCommand.RaiseCanExecuteChanged();
        SaveChangesCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
        OpenModsFolderCommand.RaiseCanExecuteChanged();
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
            _pendingLocalIds.Remove(id);
            RefreshItems();
            return;
        }
        if (selected)
        {
            if (!_pendingLocalIds.Contains(id))
                _pendingLocalIds.Add(id);
        }
        else
        {
            _pendingLocalIds.RemoveAll(candidate => string.Equals(candidate, id, StringComparison.Ordinal));
        }
        SetStatus(selected
                ? T("已加入待安装队列，可调整顺序后点击“安装”。")
                : T("已从待安装队列移出插件。"),
            RuntimeStatusSeverity.Info);
        RefreshItems();
    }

    private InstalledMod[] GetSelectedLocalMods(IReadOnlyList<InstalledMod> mods) =>
        _pendingLocalIds
            .Select(id => mods.FirstOrDefault(mod => string.Equals(mod.Id, id, StringComparison.Ordinal)))
            .Where(mod => mod is not null && !mod.Installed)
            .Select(mod => mod!)
            .ToArray();

    private void MovePending(string id, int offset)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        var index = _pendingLocalIds.IndexOf(id);
        if (index < 0)
            return;
        var target = index + offset;
        if (target < 0 || target >= _pendingLocalIds.Count)
            return;
        (_pendingLocalIds[index], _pendingLocalIds[target]) = (_pendingLocalIds[target], _pendingLocalIds[index]);
        SetStatus(T("待安装队列顺序已更新。"), RuntimeStatusSeverity.Info);
        RefreshItems();
    }

    private void RemovePendingItem(string id)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (!_pendingLocalIds.Remove(id))
            return;
        SetStatus(T("已从待安装队列移出插件。"), RuntimeStatusSeverity.Info);
        RefreshItems();
    }

    public void CommitDraggedPendingOrder()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            RefreshItems();
            return;
        }
        var ordered = PendingItems
            .Select(item => item.Id)
            .Where(id => _pendingLocalIds.Contains(id))
            .ToList();
        ordered.AddRange(_pendingLocalIds.Where(id => !ordered.Contains(id)));
        _pendingLocalIds.Clear();
        _pendingLocalIds.AddRange(ordered);
        SetStatus(T("待安装队列顺序已更新。"), RuntimeStatusSeverity.Info);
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
                F("「{0}」依赖「{1}」（版本要求：{2}），请先将该插件加入待安装队列。",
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
                F("「{0}」必须在「{1}」之后加载，请调整安装顺序。", issue.ModTitle, related),
            ModInstallIssueKind.LoadBeforeViolation =>
                F("「{0}」必须在「{1}」之前加载，请调整安装顺序。", issue.ModTitle, related),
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

    private static int CountManagedChanges(
        IReadOnlyList<InstalledMod> enabledInstalled,
        ModActiveBuildInfo? active)
    {
        if (active is null)
            return enabledInstalled.Count;
        var activeById = active.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var desiredById = enabledInstalled.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var changed = 0;
        foreach (var mod in enabledInstalled)
        {
            if (!activeById.TryGetValue(mod.Id, out var built) ||
                !string.Equals(built.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase))
                changed++;
        }
        foreach (var built in active.Mods)
        {
            if (!desiredById.ContainsKey(built.Id))
                changed++;
        }
        if (changed == 0 && enabledInstalled.Count == active.Mods.Count)
        {
            for (var index = 0; index < enabledInstalled.Count; index++)
            {
                if (!string.Equals(enabledInstalled[index].Id, active.Mods[index].Id, StringComparison.Ordinal))
                    changed++;
            }
        }
        return changed;
    }

    private void OnModsChanged(object? sender, EventArgs e) =>
        Context.Dispatcher.Post(() =>
        {
            RefreshItems();
        });

    private void SetStatus(string message, RuntimeStatusSeverity severity = RuntimeStatusSeverity.Neutral)
    {
        _statusMessage = message;
        _statusSeverity = severity;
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
