using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class ModCatalogCategoryOption : ObservableObject
{
    private bool _isSelected;
    private string _label;
    private int _count;

    public ModCatalogCategoryOption(string key, string label, int count)
    {
        Key = key;
        _label = label;
        _count = count;
    }

    public string Key { get; }
    public string Label
    {
        get => _label;
        private set
        {
            if (SetProperty(ref _label, value))
                OnPropertyChanged(nameof(DisplayName));
        }
    }
    public int Count
    {
        get => _count;
        private set
        {
            if (SetProperty(ref _count, value))
                OnPropertyChanged(nameof(CountText));
        }
    }
    public string CountText => Count.ToString(CultureInfo.InvariantCulture);
    public string DisplayName => Label;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void Update(string label, int count)
    {
        Label = label;
        Count = count;
    }
}

public sealed record ModCatalogSortOption(string Key, string Title)
{
    public override string ToString() => Title;
}

public sealed class ModCatalogDownloadEnqueuedEventArgs : EventArgs
{
    public ModCatalogDownloadEnqueuedEventArgs(
        string? key,
        string chipLabel,
        int addedCount,
        bool isBatch)
    {
        Key = key;
        ChipLabel = chipLabel;
        AddedCount = addedCount;
        IsBatch = isBatch;
    }

    public string? Key { get; }
    public string ChipLabel { get; }
    public int AddedCount { get; }
    public bool IsBatch { get; }
}

/// <summary>
/// One catalog MOD row. Sorting/filtering is driven by the owning view model;
/// checkbox state is a multi-download selection and is independent from which
/// card is currently displayed in the detail pane.
/// </summary>
public sealed class ModCatalogItemViewModel : ObservableObject
{
    private bool _isChecked;
    private bool _isSelected;
    private bool _iconRequested;
    private ImageSource? _icon;
    private readonly bool _canBatchSelect;
    private readonly ModCatalogViewModel _owner;

    public ModCatalogItemViewModel(
        ModCatalogViewModel owner,
        ModCatalogMod mod,
        ModCatalogArtifact artifact,
        bool canBatchSelect)
    {
        _owner = owner;
        Mod = mod;
        Artifact = artifact;
        _canBatchSelect = canBatchSelect;
        Attachments = mod.Attachments
            .Select(attachment => new ModCatalogAttachmentViewModel(owner, mod, attachment))
            .ToArray();
        DownloadCommand = new AsyncRelayCommand(
            () => owner.DownloadSingleAsync(this),
            () => CanDownload,
            owner.HandleCommandError);
    }

    public ModCatalogMod Mod { get; }
    public ModCatalogArtifact Artifact { get; }
    public IReadOnlyList<ModCatalogAttachmentViewModel> Attachments { get; }
    public bool HasAttachments => Attachments.Count > 0;
    public string AttachmentSectionLabel => LauncherLocalization.T("附件 / 文档");
    public string AttachmentCountText =>
        LauncherLocalization.F("附件 {0} 项", Attachments.Count);
    public string AttachmentSectionNote => LauncherLocalization.T(
        "作者提供的参考资料，不是安装包；仅保存到所选位置，不参与安装或启用。");
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetProperty(ref _icon, value))
                OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => _icon is not null;

    public void EnsureIconLoaded()
    {
        if (_iconRequested || Mod.Icon is null)
            return;
        _iconRequested = true;
        _ = LoadIconAsync();
    }

    private async Task LoadIconAsync()
    {
        try
        {
            var icon = await _owner.LoadIconAsync(Mod.Icon!).ConfigureAwait(true);
            if (icon is not null)
                Icon = icon;
        }
        catch
        {
            Icon = null;
        }
    }

    public string ModId => Mod.Id;
    public string ArtifactId => Artifact.Id;
    public string Key => Mod.Id + ":" + Artifact.Id + ":" + Artifact.Sha256;
    public string ReleaseTag => Artifact.ReleaseTag ?? string.Empty;
    public bool HasReleaseTag => !string.IsNullOrWhiteSpace(Artifact.ReleaseTag);
    public string ReleaseTagLabel => HasReleaseTag ? "RELEASE // " + Artifact.ReleaseTag : string.Empty;
    internal DateTimeOffset ReleaseSortTimeUtc => Mod.PublishedAtUtc ?? Mod.UpdatedAtUtc;
    public string Title => Mod.Name.Resolve(LauncherLocalization.CurrentLanguage);
    public string Summary => Mod.Summary.Resolve(LauncherLocalization.CurrentLanguage);
    public string Description => Mod.Description.Resolve(LauncherLocalization.CurrentLanguage);
    public string Version => Mod.Version;
    public string VersionText => "v" + Mod.Version;
    public string AuthorText => string.Join(", ", Mod.Authors);
    public string CategoryLabel => _owner.ResolveCategoryLabel(Mod.Category);
    public string CategoryCode => ModCatalogViewModel.ResolveCategoryCode(Mod.Category);
    public string CategoryCaption => ModCatalogViewModel.ResolveCategoryCaption(Mod.Category);
    public string TargetLabel => ModCatalogViewModel.ResolveTargetLabel(Artifact.Target);
    public bool ShowTargetLabel => !string.Equals(Artifact.Target, "client", StringComparison.Ordinal);
    public string ChannelLabel => ModCatalogViewModel.ResolveChannelLabel(Mod.Channel);
    public string MaturityLabel => ModCatalogViewModel.ResolveMaturityLabel(Mod.Maturity);
    public string SizeText => ModCatalogViewModel.FormatBytes(Artifact.Size);
    public string FileName => Artifact.FileName;
    public string HashText => Artifact.Sha256.Length > 17
        ? Artifact.Sha256[..8] + "…" + Artifact.Sha256[^7..]
        : Artifact.Sha256;
    public string UpdatedText => LauncherLocalization.F("更新于 {0}",
        Mod.UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    public string AuthorWithDateText =>
        LauncherLocalization.F("作者 {0}　·　{1}", AuthorText, UpdatedText);
    public string SourceUrl => Mod.SourceUrl;
    public string BadgeText => string.Join(" · ", new[] { ChannelLabel, MaturityLabel });
    public string RequiresText
    {
        get
        {
            if (Artifact.Requires.Count == 0)
                return LauncherLocalization.T("无");
            var items = new List<string>();
            foreach (var reference in Artifact.Requires)
            {
                var target = _owner.FindCatalogMod(reference.ModId);
                var name = target?.Name.Resolve(LauncherLocalization.CurrentLanguage)
                           ?? reference.ModId + "/" + reference.ArtifactId;
                items.Add(name + " · " + reference.VersionRange);
            }

            return string.Join("；", items);
        }
    }
    public string DependencyNoteText =>
        LauncherLocalization.T("仅安装时检查；下载不会自动带入依赖。");
    public string DownloadLabel => LauncherLocalization.T("下载");
    public string SourceLabel => LauncherLocalization.T("来源");
    public string DownloadInfoLabel => LauncherLocalization.T("下载信息");
    public string VersionFieldLabel => LauncherLocalization.T("版本");
    public string FileFieldLabel => LauncherLocalization.T("安装包");
    public string SizeFieldLabel => LauncherLocalization.T("大小");
    public string HashFieldLabel => LauncherLocalization.T("SHA-256");
    public string RequiresLabel => LauncherLocalization.T("安装前需要");
    public string DownloadCaption => LauncherLocalization.T(
        "校验大小与 SHA-256 后加入本地插件目录，不修改游戏文件；安装仍在「MOD 管理」中完成。");
    private bool IsActiveQueueItem =>
        QueueItem is { } queued && ModCatalogDownloadService.IsActiveState(queued.State);
    public bool CanBatchSelect => _canBatchSelect && !IsDownloaded && !IsActiveQueueItem;
    public bool HasLocalCopy => _owner.FindLocal(Artifact.Sha256) is not null;
    public bool IsInstalled => _owner.FindLocal(Artifact.Sha256)?.Installed == true;
    public bool IsDownloaded => HasLocalCopy;
    public bool CanDownload =>
        _canBatchSelect && !IsDownloaded && !IsActiveQueueItem && !_owner.LibraryBusy;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
                return;
            if (value && !CanBatchSelect)
            {
                OnPropertyChanged();
                return;
            }

            _isChecked = value;
            OnPropertyChanged();
            _owner.OnItemCheckedChanged(this, value);
        }
    }
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
    public ModCatalogDownloadItem? QueueItem => _owner.GetQueueItem(Key);
    public string DownloadButtonText
    {
        get
        {
            var queued = QueueItem;
            if (queued?.State is ModCatalogDownloadState.Queued)
                return LauncherLocalization.T("等待中");
            if (queued?.State is ModCatalogDownloadState.Downloading)
                return LauncherLocalization.F("下载中 {0}%", ModCatalogViewModel.Percent(queued));
            if (queued?.State is ModCatalogDownloadState.Importing)
                return LauncherLocalization.T("写入中");
            if (IsInstalled)
                return LauncherLocalization.T("已安装");
            if (IsDownloaded)
                return LauncherLocalization.T("已下载");
            if (!_canBatchSelect)
                return LauncherLocalization.T("暂不支持");
            if (_owner.LibraryBusy)
                return LauncherLocalization.T("暂不可下载");
            if (queued?.State is ModCatalogDownloadState.Failed or ModCatalogDownloadState.Canceled)
                return LauncherLocalization.T("重新下载");
            return DownloadLabel;
        }
    }
    public string ActionStatusText
    {
        get
        {
            if (IsInstalled || IsDownloaded)
                return string.Empty;
            if (QueueItem?.State is ModCatalogDownloadState.Failed)
                return LauncherLocalization.T("下载失败");
            if (QueueItem?.State is ModCatalogDownloadState.Canceled)
                return LauncherLocalization.T("已取消");
            return string.Empty;
        }
    }
    public bool HasActionStatus => !string.IsNullOrEmpty(ActionStatusText);
    public string DownloadTooltip
    {
        get
        {
            if (!_canBatchSelect)
                return LauncherLocalization.T("当前启动器暂不支持自动下载这个安装物。");
            if (IsDownloaded)
                return LauncherLocalization.T("安装包已在本地插件目录中。");
            if (IsActiveQueueItem)
                return LauncherLocalization.T("当前安装包已在下载队列中。");
            if (_owner.LibraryBusy)
                return LauncherLocalization.T("请先完全退出 BFV 并等待 MOD 安装结束。");
            return LauncherLocalization.T("下载并校验后加入本地插件目录，不自动安装。");
        }
    }
    public AsyncRelayCommand DownloadCommand { get; }

    public void SetCheckedSilently(bool value)
    {
        if (_isChecked == value)
            return;
        _isChecked = value;
        OnPropertyChanged(nameof(IsChecked));
    }

    public void RefreshState()
    {
        OnPropertyChanged(nameof(HasLocalCopy));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(IsDownloaded));
        RefreshQueueState();
    }

    internal void RefreshQueueState()
    {
        OnPropertyChanged(nameof(CanBatchSelect));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(QueueItem));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(ActionStatusText));
        OnPropertyChanged(nameof(HasActionStatus));
        OnPropertyChanged(nameof(DownloadTooltip));
        DownloadCommand.RaiseCanExecuteChanged();
    }

    public void RefreshAttachmentStates()
    {
        foreach (var attachment in Attachments)
            attachment.RefreshState();
    }

    public ModCatalogDownloadRequest CreateDownloadRequest(ModCatalogSnapshot snapshot) => new(
        Key, Mod.Id, Artifact.Id, Title, Artifact.FileName, Artifact.Url, Artifact.Size,
        Artifact.Sha256, snapshot.Revision,
        ModCatalogDetailSnapshot.Create(snapshot, Mod, Artifact));
}

/// <summary>
/// One non-installable reference attachment shown inside the selected MOD's
/// detail card. Its state is independent from package downloads and installation.
/// </summary>
public sealed class ModCatalogAttachmentViewModel : ObservableObject
{
    private readonly ModCatalogViewModel _owner;

    public ModCatalogAttachmentViewModel(
        ModCatalogViewModel owner,
        ModCatalogMod mod,
        ModCatalogAttachment attachment)
    {
        _owner = owner;
        ModId = mod.Id;
        Attachment = attachment;
        DownloadCommand = new AsyncRelayCommand(
            () => owner.DownloadAttachmentAsync(this),
            () => CanDownload,
            owner.HandleAttachmentError);
        CancelCommand = new RelayCommand(
            () => owner.CancelAttachment(Key),
            () => CanCancel);
        OpenFolderCommand = new AsyncRelayCommand(
            () => owner.OpenAttachmentFolderAsync(this),
            () => CanOpenFolder,
            owner.HandleAttachmentError);
    }

    private ModCatalogAttachmentDownloadItem? Record =>
        _owner.GetAttachmentDownload(Key);

    public string ModId { get; }
    public ModCatalogAttachment Attachment { get; }
    public string Key => ModId + ":" + Attachment.Id + ":" + Attachment.Sha256;
    public string Title => Attachment.Title.Resolve(LauncherLocalization.CurrentLanguage);
    public string RoleLabel => ModCatalogViewModel.ResolveAttachmentRoleLabel(Attachment.Role);
    public string FileName => Attachment.FileName;
    public string SizeText => ModCatalogViewModel.FormatBytes(Attachment.Size);
    public string FileMetaText => FileName + " · " + SizeText;
    public string Description =>
        Attachment.Description?.Resolve(LauncherLocalization.CurrentLanguage) ?? string.Empty;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string OptionalMetaText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Attachment.Language))
                parts.Add(Attachment.Language);
            if (!string.IsNullOrWhiteSpace(Attachment.ContentType))
                parts.Add(Attachment.ContentType);
            return string.Join(" · ", parts);
        }
    }
    public bool HasOptionalMeta => !string.IsNullOrWhiteSpace(OptionalMetaText);
    private ModCatalogAttachmentDownloadState? State => Record?.State;
    public bool IsActive =>
        State is ModCatalogAttachmentDownloadState.Selecting or
            ModCatalogAttachmentDownloadState.Downloading or
            ModCatalogAttachmentDownloadState.Verifying;
    public bool ShowProgress =>
        State is ModCatalogAttachmentDownloadState.Downloading or
            ModCatalogAttachmentDownloadState.Verifying;
    public bool CanDownload => !IsActive;
    public bool CanCancel =>
        State is ModCatalogAttachmentDownloadState.Downloading or
            ModCatalogAttachmentDownloadState.Verifying;
    public bool CanOpenFolder =>
        State == ModCatalogAttachmentDownloadState.Completed &&
        !string.IsNullOrWhiteSpace(Record?.SavedPath);
    public double Progress
    {
        get
        {
            var record = Record;
            return record is null || record.Size <= 0
                ? 0
                : Math.Clamp((double)record.ReceivedBytes / record.Size * 100, 0, 100);
        }
    }
    public string DownloadButtonText => State switch
    {
        ModCatalogAttachmentDownloadState.Selecting => LauncherLocalization.T("选择保存位置…"),
        ModCatalogAttachmentDownloadState.Downloading =>
            LauncherLocalization.F("下载中 {0}%", Progress),
        ModCatalogAttachmentDownloadState.Verifying => LauncherLocalization.T("正在校验…"),
        ModCatalogAttachmentDownloadState.Completed => LauncherLocalization.T("再次保存"),
        ModCatalogAttachmentDownloadState.Failed => LauncherLocalization.T("重试下载"),
        ModCatalogAttachmentDownloadState.Canceled => LauncherLocalization.T("重新下载"),
        _ => LauncherLocalization.T("下载附件")
    };
    public string StatusText
    {
        get
        {
            var record = Record;
            if (record is null)
                return string.Empty;
            return record.State switch
            {
                ModCatalogAttachmentDownloadState.Selecting => string.Empty,
                ModCatalogAttachmentDownloadState.Downloading =>
                    ModCatalogViewModel.FormatBytes(record.ReceivedBytes) + " / " +
                    ModCatalogViewModel.FormatBytes(record.Size),
                ModCatalogAttachmentDownloadState.Verifying =>
                    LauncherLocalization.T("正在核对大小与 SHA-256…"),
                ModCatalogAttachmentDownloadState.Completed =>
                    LauncherLocalization.T("已保存"),
                ModCatalogAttachmentDownloadState.Failed =>
                    string.IsNullOrWhiteSpace(record.Error)
                        ? LauncherLocalization.T("下载失败")
                        : record.Error,
                ModCatalogAttachmentDownloadState.Canceled =>
                    LauncherLocalization.T("已取消"),
                _ => string.Empty
            };
        }
    }
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusText);
    public RuntimeStatusSeverity StatusSeverity
    {
        get
        {
            var record = Record;
            return record?.State switch
            {
                ModCatalogAttachmentDownloadState.Completed => RuntimeStatusSeverity.Success,
                ModCatalogAttachmentDownloadState.Failed => RuntimeStatusSeverity.Error,
                ModCatalogAttachmentDownloadState.Canceled => RuntimeStatusSeverity.Warning,
                null or ModCatalogAttachmentDownloadState.Selecting => RuntimeStatusSeverity.Neutral,
                _ => RuntimeStatusSeverity.Info
            };
        }
    }
    public string SavedPath => Record?.SavedPath ?? string.Empty;
    public string CancelLabel => LauncherLocalization.T("取消");
    public string OpenFolderLabel => LauncherLocalization.T("打开所在文件夹");
    public AsyncRelayCommand DownloadCommand { get; }
    public RelayCommand CancelCommand { get; }
    public AsyncRelayCommand OpenFolderCommand { get; }

    public void RefreshState()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ShowProgress));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanOpenFolder));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(SavedPath));
        DownloadCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        OpenFolderCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>One visible row in the non-modal download queue panel.</summary>
public sealed class ModCatalogDownloadViewModel : ObservableObject
{
    private readonly ModCatalogViewModel _owner;
    private ModCatalogDownloadItem _item;
    private string _title;

    public ModCatalogDownloadViewModel(ModCatalogViewModel owner, ModCatalogDownloadItem item, string title)
    {
        _owner = owner;
        _item = item;
        _title = title;
        CancelCommand = new RelayCommand(() => _owner.CancelDownload(Key), () => CanCancel);
    }

    public string Key => _item.Key;
    public string Title => _title;
    public string FileName => _item.FileName;
    public long Size => _item.Size;
    public ModCatalogDownloadState State => _item.State;
    public bool CanCancel => State is ModCatalogDownloadState.Queued or
        ModCatalogDownloadState.Downloading or ModCatalogDownloadState.Importing;
    public double Progress => Size <= 0 ? 0 : Math.Clamp((double)_item.ReceivedBytes / Size * 100, 0, 100);
    public bool IsActive => State is ModCatalogDownloadState.Downloading or ModCatalogDownloadState.Importing;
    public string StateText
    {
        get
        {
            return State switch
            {
                ModCatalogDownloadState.Queued => LauncherLocalization.T("等待中"),
                ModCatalogDownloadState.Downloading => LauncherLocalization.F("下载中 {0}%", ModCatalogViewModel.Percent(_item)),
                ModCatalogDownloadState.Importing => LauncherLocalization.T("正在加入本地库…"),
                ModCatalogDownloadState.Completed => LauncherLocalization.T("已下载"),
                ModCatalogDownloadState.AlreadyPresent => LauncherLocalization.T("已存在"),
                ModCatalogDownloadState.Failed => LauncherLocalization.T("下载失败"),
                ModCatalogDownloadState.Canceled => LauncherLocalization.T("已取消"),
                _ => string.Empty
            };
        }
    }
    public string DetailText
    {
        get
        {
            if (State == ModCatalogDownloadState.Failed && !string.IsNullOrWhiteSpace(_item.Error))
                return _item.Error;
            if (State == ModCatalogDownloadState.Downloading)
                return ModCatalogViewModel.FormatBytes(_item.ReceivedBytes) + " / " +
                       ModCatalogViewModel.FormatBytes(Size);
            if (State == ModCatalogDownloadState.Importing)
                return LauncherLocalization.T("正在校验并写入本地插件目录。");
            if (State == ModCatalogDownloadState.Canceled)
                return LauncherLocalization.T("未完成的数据已清理。");
            return ModCatalogViewModel.FormatBytes(Size);
        }
    }
    public bool IsFailed => State == ModCatalogDownloadState.Failed;
    public string CancelLabel => LauncherLocalization.T("取消");
    public RelayCommand CancelCommand { get; }

    public void Update(ModCatalogDownloadItem item, string title)
    {
        var previous = _item;
        var titleChanged = !string.Equals(_title, title, StringComparison.Ordinal);
        var stateChanged = previous.State != item.State;
        var sizeChanged = previous.Size != item.Size;
        var progressChanged = previous.ReceivedBytes != item.ReceivedBytes || sizeChanged;
        var errorChanged = !string.Equals(previous.Error, item.Error, StringComparison.Ordinal);
        _item = item;
        _title = title;
        if (titleChanged)
            OnPropertyChanged(nameof(Title));
        if (stateChanged)
        {
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(IsFailed));
            CancelCommand.RaiseCanExecuteChanged();
        }
        if (stateChanged || progressChanged)
        {
            OnPropertyChanged(nameof(Progress));
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(DetailText));
        }
        else if (errorChanged || sizeChanged)
        {
            OnPropertyChanged(nameof(DetailText));
        }
    }

    public void RefreshLocalization() => OnPropertyChanged(string.Empty);
}

/// <summary>
/// The online community catalog page. It only browses the cached snapshot and
/// adds validated packages to the existing local plugin library; all Frosty
/// installation and launch behavior stays in the existing MOD management flow.
/// </summary>
public sealed class ModCatalogViewModel : LocalizedViewModelBase
{
    private const string AllCategoryKey = "";
    private const string UnknownCategoryKey = "__other";
    private const int PageSize = 20;
    private ModCatalogCacheEntry? _cacheEntry;
    private ModCatalogSnapshot? _snapshot;
    private IReadOnlyList<ModCatalogCategory> _categoryField = ModCatalogCategoryCache.Defaults;
    private readonly List<ModCatalogItemViewModel> _allItems = new();
    private IReadOnlyList<ModCatalogItemViewModel> _filteredItems = Array.Empty<ModCatalogItemViewModel>();
    private readonly HashSet<string> _checkedKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InstalledMod> _localBySha = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModCatalogDownloadItem> _queueByKey = new(StringComparer.Ordinal);
    private ModCatalogCategoryOption? _selectedCategory;
    private ModCatalogItemViewModel? _selectedItem;
    private ModCatalogSortOption _selectedSort;
    private string _query = string.Empty;
    private bool _showBeta = true;
    private bool _isRefreshing;
    private bool _isQueueOpen;
    private int _pageIndex;
    private int _pageCount = 1;
    private bool _queueBusy;
    private bool _libraryBusy;
    private bool _autoRefreshAttempted;
    private string _sourceSignature = string.Empty;
    private bool _disposed;
    private string _statusMessage = string.Empty;
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private int _queueRefreshPending;

    public ModCatalogViewModel(LauncherContext context)
        : base(context, PageIds.ModCatalog, "模组库", isFeaturePage: false)
    {
        SortOptions = BuildSortOptions();
        _selectedSort = SortOptions[0];
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(manual: true), () => !IsRefreshing, HandleCommandError);
        BatchActionCommand = new AsyncRelayCommand(
            BatchActionAsync, () => CanBatchAction, HandleCommandError);
        ClearSelectionCommand = new RelayCommand(ClearSelection, () => SelectionCount > 0);
        CancelAllCommand = new RelayCommand(() => Context.CatalogDownloads.CancelAll(), () => HasActiveQueue);
        ClearQueueCommand = new RelayCommand(ClearQueue, () => HasQueueItems && !_queueBusy);
        OpenModsCommand = new AsyncRelayCommand(OpenModsAsync, () => true, HandleCommandError);
        OpenQueueCommand = new RelayCommand(OpenQueuePopup);
        FirstPageCommand = new RelayCommand(() => GoToPage(0), () => _pageIndex > 0);
        PreviousPageCommand = new RelayCommand(() => GoToPage(_pageIndex - 1), () => _pageIndex > 0);
        NextPageCommand = new RelayCommand(() => GoToPage(_pageIndex + 1), () => _pageIndex + 1 < _pageCount);
        LastPageCommand = new RelayCommand(() => GoToPage(_pageCount - 1), () => _pageIndex + 1 < _pageCount);
        Context.CatalogDownloads.Changed += OnQueueChanged;
        Context.CatalogAttachmentDownloads.Changed += OnAttachmentChanged;
        Context.Mods.Changed += OnLibraryChanged;
        Context.ModBuilder.Changed += OnLibraryChanged;

        RefreshLibrarySnapshot();
        _categoryField = ModCatalogCategoryCache.TryLoad(Context.Paths.ModCatalogCategoriesPath) ??
                         ModCatalogCategoryCache.Defaults;
        ApplySourceFromSettings();
        RefreshQueueState();
        if (!string.IsNullOrWhiteSpace(Context.Mods.LoadError))
            SetStatus(T("MOD 列表无法读取，下载的文件仍会保存到插件目录。"), RuntimeStatusSeverity.Warning);
    }

    public ObservableCollection<ModCatalogCategoryOption> Categories { get; } = new();
    public ObservableCollection<ModCatalogItemViewModel> Items { get; } = new();
    public ObservableCollection<ModCatalogDownloadViewModel> QueueItems { get; } = new();
    public IReadOnlyList<ModCatalogSortOption> SortOptions { get; private set; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand BatchActionCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand CancelAllCommand { get; }
    public RelayCommand ClearQueueCommand { get; }
    public AsyncRelayCommand OpenModsCommand { get; }
    public RelayCommand OpenQueueCommand { get; }
    public RelayCommand FirstPageCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand LastPageCommand { get; }
    public event EventHandler? PageChanged;
    public event EventHandler<ModCatalogDownloadEnqueuedEventArgs>? DownloadEnqueued;
    public Func<string, Task>? NavigateRequested { get; set; }
    public bool AutoRefreshOnActivate { get; set; } = true;

    public ModCatalogCategoryOption? SelectedCategory
    {
        get => _selectedCategory;
        private set
        {
            if (ReferenceEquals(_selectedCategory, value))
                return;
            if (_selectedCategory is not null)
                _selectedCategory.IsSelected = false;
            _selectedCategory = value;
            if (_selectedCategory is not null)
                _selectedCategory.IsSelected = true;
            OnPropertyChanged();
            ApplyFilters();
        }
    }
    public ModCatalogItemViewModel? SelectedItem
    {
        get => _selectedItem;
        private set
        {
            if (ReferenceEquals(_selectedItem, value))
                return;
            if (_selectedItem is not null)
                _selectedItem.IsSelected = false;
            _selectedItem = value;
            if (_selectedItem is not null)
                _selectedItem.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
        }
    }
    public ModCatalogSortOption SelectedSort
    {
        get => _selectedSort;
        set
        {
            if (value is null || !SetProperty(ref _selectedSort, value))
                return;
            ApplyFilters();
        }
    }
    public string Query
    {
        get => _query;
        set
        {
            if (!SetProperty(ref _query, value ?? string.Empty))
                return;
            ApplyFilters();
        }
    }
    public bool ShowBeta
    {
        get => _showBeta;
        set
        {
            if (!SetProperty(ref _showBeta, value))
                return;
            ApplyFilters();
        }
    }
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (!SetProperty(ref _isRefreshing, value))
                return;
            OnPropertyChanged(nameof(HasStatusArea));
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsQueueOpen
    {
        get => _isQueueOpen;
        private set => SetProperty(ref _isQueueOpen, value);
    }
    public bool HasSnapshot => _snapshot is not null;
    public bool HasItems => Items.Count > 0;
    public int PageIndex => _pageIndex;
    public int PageCount => _pageCount;
    public int TotalCount => _filteredItems.Count;
    public bool HasSelection => SelectedItem is not null;
    public bool HasQueueItems => QueueItems.Count > 0;
    public int ActiveQueueCount => QueueItems.Count(item => item.CanCancel);
    public bool HasActiveQueue => ActiveQueueCount > 0;
    public bool HasQueueBadge => ActiveQueueCount > 0;
    public string QueueBadgeText => ActiveQueueCount > 99
        ? "99+"
        : ActiveQueueCount.ToString(CultureInfo.InvariantCulture);
    public bool QueueBusy => _queueBusy;
    public bool LibraryBusy => _libraryBusy;
    public string EmptyText => _snapshot is null
        ? T("尚未获取模组目录。请点击“刷新目录”后重试。")
        : _allItems.Count == 0
            ? T("目录中暂时没有模组。")
            : T("当前筛选条件下没有模组。");
    public string RefreshLabel => T("刷新目录");
    public string DownloadLabel => T("下载");
    public string BetaFilterLabel => T("显示测试版");
    public string CategorySectionLabel => T("分类");
    public string SourceLabel => T("目录来源");
    public string RevisionLabel => T("目录 revision");
    public string SortLabel => T("排序");
    public string SelectAllLabel => T("全选当前结果");
    public string ClearSelectionLabel => T("清除");
    public string SearchPlaceholder => T("搜索模组、作者或标签");
    public string SubtitleText =>
        T("浏览 Tonga-Pilot-Mod 目录，选择模组并下载；下载后由「MOD 管理」完成安装。");
    public string EmptyDetailText => T("选择一个模组查看详情。");
    public string PageText => F("第 {0} / {1} 页 · 共 {2} 个模组", _pageIndex + 1, Math.Max(1, _pageCount), _filteredItems.Count);
    public string FirstPageLabel => T("首页");
    public string PreviousPageLabel => T("上一页");
    public string NextPageLabel => T("下一页");
    public string LastPageLabel => T("末页");
    public string SourceText => _cacheEntry is null ? T("尚未同步") : ResolveSourceName(_cacheEntry.SourceUrl);
    public string RevisionText => _snapshot is null ? "—" : _snapshot.Revision[..Math.Min(8, _snapshot.Revision.Length)] + "…";
    public string CategoryCountText => F("{0} 个主分类", _categoryField.Count);
    public string CollectionSummaryText => _snapshot is null
        ? T("尚未同步")
        : F("推荐组合 {0} 个", _snapshot.CollectionCount);
    public string ColumnHintText => T("选择模组下载；勾选多个后点击“下载所选”。下载不会安装或修改游戏文件。");
    public int SelectionCount => _checkedKeys.Count;
    public string SelectionText => F("已选择 {0} 项", SelectionCount);
    public bool? SelectAllState
    {
        get
        {
            var selectable = _filteredItems.Where(item => item.CanBatchSelect).ToArray();
            if (selectable.Length == 0)
                return false;
            var selected = selectable.Count(item => item.IsChecked);
            return selected == 0 ? false : selected == selectable.Length ? true : null;
        }
    }
    public bool CanDownloadSelected =>
        SelectionCount > 0 && !_libraryBusy;
    public bool CanBatchAction => CanDownloadSelected;
    public string BatchButtonText => F("下载所选 ({0})", SelectionCount);
    public string BatchTooltip => _libraryBusy
        ? T("请先完全退出 BFV 并等待 MOD 安装结束。")
        : SelectionCount == 0
            ? T("勾选要下载的模组；可继续追加，队列会按顺序执行。")
            : T("下载选中的安装包并校验后加入本地插件目录，不自动安装。");
    public string QueueSummaryText
    {
        get
        {
            if (QueueItems.Count == 0)
                return string.Empty;
            var running = QueueItems.Count(item => item.CanCancel);
            var queued = QueueItems.Count(item => item.State == ModCatalogDownloadState.Queued);
            return running > 0
                ? F("{0} 项 · 进行中 {1} / 等待 {2}", QueueItems.Count, running - queued, queued)
                : F("{0} 项 · 已结束", QueueItems.Count);
        }
    }
    public string ClearQueueLabel => T("清空");
    public string CancelAllLabel => T("全部取消");
    public string QueueButtonLabel => T("下载队列");
    public string QueueButtonTooltip => HasQueueBadge
        ? F("下载队列：{0} 项未完成，其中 {1} 项处理中，{2} 项等待。点击查看。",
            ActiveQueueCount,
            ActiveQueueCount - QueueItems.Count(item => item.State == ModCatalogDownloadState.Queued),
            QueueItems.Count(item => item.State == ModCatalogDownloadState.Queued))
        : T("查看下载队列和进度。");
    public string QueueButtonAccessibleName => HasQueueBadge
        ? F("下载队列，{0} 项未完成，其中 {1} 项处理中，{2} 项等待。",
            ActiveQueueCount,
            ActiveQueueCount - QueueItems.Count(item => item.State == ModCatalogDownloadState.Queued),
            QueueItems.Count(item => item.State == ModCatalogDownloadState.Queued))
        : T("下载队列，当前没有未完成任务。");
    public string QueuePopupTitle => T("下载队列");
    public string QueueCloseLabel => T("关闭");
    public string QueuePopupHint => T("下载在后台继续；关闭弹窗后可通过页头的“下载队列”重新打开。");
    public string QueueEmptyText => T("当前没有下载任务。");
    public string QueueEmptyHint => T("在列表中勾选模组并点击“下载”，进度会显示在这里。");
    public string StatusMessage => _statusMessage;
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);
    public bool HasStatusArea => IsRefreshing || HasStatusMessage;

    public override void OnActivated()
    {
        RefreshLibrarySnapshot();
        RefreshQueueState();
        var sourceChanged = ApplySourceFromSettings();
        if (AutoRefreshOnActivate && (sourceChanged || !_autoRefreshAttempted))
        {
            _autoRefreshAttempted = true;
            _ = RefreshAsync(manual: false);
        }
    }

    public override void OnDeactivated()
    {
        IsQueueOpen = false;
    }

    public void SelectCategory(string? key)
    {
        var targetKey = key ?? AllCategoryKey;
        var option = Categories.FirstOrDefault(category =>
                         string.Equals(category.Key, targetKey, StringComparison.Ordinal)) ??
                     Categories.FirstOrDefault();
        if (option is not null)
            SelectedCategory = option;
    }

    public void SelectItem(ModCatalogItemViewModel? item)
    {
        if (item is not null && Items.Contains(item))
            SelectedItem = item;
    }

    public void ToggleSelectAllVisible()
    {
        var selectable = _filteredItems.Where(item => item.CanBatchSelect).ToArray();
        if (selectable.Length == 0)
            return;
        var allSelected = selectable.All(item => item.IsChecked);
        foreach (var item in selectable)
        {
            var value = !allSelected;
            if (value)
                _checkedKeys.Add(item.Key);
            else
                _checkedKeys.Remove(item.Key);
            item.SetCheckedSilently(value);
        }

        UpdateSelectionSummary();
    }

    public async Task DownloadSingleAsync(ModCatalogItemViewModel item)
    {
        if (!item.CanDownload)
            return;
        await EnqueueAsync(new[] { item }, isBatch: false);
    }

    private async Task DownloadSelectedAsync()
    {
        if (!CanDownloadSelected)
            return;
        var selected = _allItems.Where(item => item.IsChecked && item.CanBatchSelect).ToArray();
        if (selected.Length == 0)
            return;
        await EnqueueAsync(selected, isBatch: true);
    }

    private Task BatchActionAsync() => DownloadSelectedAsync();

    public void OpenQueuePopup()
    {
        IsQueueOpen = true;
    }

    public void CloseQueuePopup() => IsQueueOpen = false;

    private async Task EnqueueAsync(IReadOnlyList<ModCatalogItemViewModel> items, bool isBatch)
    {
        var snapshot = _snapshot;
        if (snapshot is null || items.Count == 0)
            return;
        var requests = items
            .Select(item => item.CreateDownloadRequest(snapshot))
            .ToArray();
        try
        {
            var added = await Context.CatalogDownloads.EnqueueAsync(requests).ConfigureAwait(true);
            if (added <= 0)
                return;
            RefreshQueueState();
            var singleItem = !isBatch && items.Count == 1 ? items[0] : null;
            DownloadEnqueued?.Invoke(this, new ModCatalogDownloadEnqueuedEventArgs(
                singleItem?.Key,
                singleItem?.CategoryCode ?? "+" + added.ToString(CultureInfo.InvariantCulture),
                added,
                isBatch));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            SetStatus(T(ex.Message), RuntimeStatusSeverity.Warning);
        }
    }

    internal void CancelDownload(string key) => Context.CatalogDownloads.CancelItem(key);

    internal ModCatalogAttachmentDownloadItem? GetAttachmentDownload(string key) =>
        Context.CatalogAttachmentDownloads.Get(key);

    internal Task DownloadAttachmentAsync(ModCatalogAttachmentViewModel attachment) =>
        Context.CatalogAttachmentDownloads.DownloadAsync(new ModCatalogAttachmentDownloadRequest(
            attachment.Key,
            attachment.ModId,
            attachment.Attachment.Id,
            attachment.Attachment.FileName,
            attachment.Attachment.Url,
            attachment.Attachment.Size,
            attachment.Attachment.Sha256,
            _snapshot?.Revision ?? string.Empty));

    internal void CancelAttachment(string key) =>
        Context.CatalogAttachmentDownloads.Cancel(key);

    internal Task OpenAttachmentFolderAsync(ModCatalogAttachmentViewModel attachment) =>
        Context.CatalogAttachmentDownloads.OpenContainingFolderAsync(attachment.Key);

    internal Task<ImageSource?> LoadIconAsync(ModCatalogIcon icon) =>
        ModCatalogIconImageCache.GetAsync(
            Context.Http,
            _cacheEntry?.SourceUrl,
            icon,
            Context.Paths.ModCatalogIconsDirectory,
            Context.Lifetime);

    private void LoadVisibleIcons()
    {
        foreach (var item in Items)
            item.EnsureIconLoaded();
    }

    private void ClearQueue()
    {
        Context.CatalogDownloads.ClearFinished();
        RefreshQueueState();
    }

    private void GoToPage(int pageIndex)
    {
        var next = Math.Clamp(pageIndex, 0, Math.Max(0, _pageCount - 1));
        if (next == _pageIndex)
            return;
        _pageIndex = next;
        LoadCurrentPage();
    }

    private async Task RefreshAsync(bool manual)
    {
        if (IsRefreshing)
            return;
        ApplySourceFromSettings();
        IsRefreshing = true;
        if (manual)
            SetStatus(T("正在刷新目录…"), RuntimeStatusSeverity.Info);
        try
        {
            var client = Context.CreateCatalogClient();
            var result = await client.FetchAsync(_cacheEntry, Context.Lifetime).ConfigureAwait(true);
            var changed = _snapshot is null ||
                          !string.Equals(_snapshot.Revision, result.Snapshot.Revision, StringComparison.Ordinal);
            var categoriesChanged = !CategoriesEqual(_categoryField, result.Snapshot.Categories);
            _cacheEntry = new ModCatalogCacheEntry(
                result.Snapshot, result.SourceUrl, result.ETag, result.CheckedAtUtc);
            ModCatalogCache.TrySave(Context.Paths.ModCatalogCachePath, _cacheEntry);
            if (categoriesChanged)
            {
                _categoryField = result.Snapshot.Categories;
                ModCatalogCategoryCache.TrySave(Context.Paths.ModCatalogCategoriesPath, _categoryField);
            }

            if (changed || categoriesChanged)
            {
                _snapshot = result.Snapshot;
                RebuildFromSnapshot(preserveSelectionKey: _selectedItem?.Key);
                SetStatus(result.IsNotModified ? T("目录已是最新。") : T("目录已更新。"), RuntimeStatusSeverity.Success);
            }
            else if (manual || !result.IsNotModified)
            {
                SetStatus(T("目录已是最新。"), RuntimeStatusSeverity.Info);
            }

            OnPropertyChanged(nameof(HasSnapshot));
            OnPropertyChanged(nameof(SourceText));
            OnPropertyChanged(nameof(RevisionText));
            OnPropertyChanged(nameof(CategoryCountText));
        }
        catch (OperationCanceledException) when (Context.Lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or
                                       InvalidDataException or IOException)
        {
            Context.Log.Warn("Catalog refresh failed: " + ex.GetType().Name);
            SetStatus(_snapshot is null
                    ? T("无法获取模组目录，请检查网络或目录来源后重试。")
                    : T("无法刷新目录，仍显示上次同步的快照。"),
                RuntimeStatusSeverity.Warning);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private bool ApplySourceFromSettings()
    {
        var client = Context.CreateCatalogClient();
        var signature = string.Join('\n', client.Sources);
        if (string.Equals(_sourceSignature, signature, StringComparison.Ordinal))
            return false;
        _sourceSignature = signature;
        var loaded = ModCatalogCache.TryLoad(Context.Paths.ModCatalogCachePath);
        _cacheEntry = loaded is not null &&
                      client.Sources.Contains(loaded.SourceUrl, StringComparer.OrdinalIgnoreCase)
            ? loaded
            : null;
        _snapshot = _cacheEntry?.Snapshot;
        if (_snapshot is not null)
        {
            _categoryField = _snapshot.Categories;
            ModCatalogCategoryCache.TrySave(Context.Paths.ModCatalogCategoriesPath, _categoryField);
        }
        RebuildFromSnapshot(preserveSelectionKey: _selectedItem?.Key);
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(RevisionText));
        OnPropertyChanged(nameof(CategoryCountText));
        return true;
    }

    private void RebuildFromSnapshot(string? preserveSelectionKey)
    {
        var selectedKey = preserveSelectionKey ?? _selectedItem?.Key;
        _allItems.Clear();
        if (_snapshot is not null)
        {
            foreach (var mod in _snapshot.Mods)
            {
                var fbmods = mod.Artifacts.Where(artifact => artifact.IsClientFbmod).ToArray();
                var primary = fbmods.Length == 1
                    ? fbmods[0]
                    : fbmods.FirstOrDefault() ?? mod.Artifacts[0];
                var canAutoDownload = fbmods.Length == 1;
                _allItems.Add(new ModCatalogItemViewModel(this, mod, primary, canAutoDownload));
            }
        }

        var validKeys = _allItems.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        _checkedKeys.RemoveWhere(key => !validKeys.Contains(key));
        foreach (var item in _allItems)
            item.SetCheckedSilently(_checkedKeys.Contains(item.Key));

        RebuildCategories();
        ApplyFilters(resetPage: false);
        if (!string.IsNullOrEmpty(selectedKey))
            SelectedItem = _allItems.FirstOrDefault(item => string.Equals(item.Key, selectedKey, StringComparison.Ordinal));
        if (SelectedItem is null || !Items.Contains(SelectedItem))
            SelectedItem = Items.FirstOrDefault();
        UpdateSelectionSummary();
        OnPropertyChanged(nameof(HasSnapshot));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(RevisionText));
        OnPropertyChanged(nameof(CategoryCountText));
        OnPropertyChanged(nameof(CollectionSummaryText));
    }

    private void RebuildCategories()
    {
        var previousKey = _selectedCategory?.Key ?? AllCategoryKey;
        var existing = Categories.ToDictionary(option => option.Key, StringComparer.Ordinal);
        var desired = new List<ModCatalogCategoryOption>();
        ModCatalogCategoryOption GetOption(string key, string label, int count)
        {
            if (!existing.TryGetValue(key, out var option))
                option = new ModCatalogCategoryOption(key, label, count);
            else
                option.Update(label, count);
            desired.Add(option);
            return option;
        }

        GetOption(AllCategoryKey, T("全部模组"), _allItems.Count);
        var known = _categoryField.Select(category => category.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var category in _categoryField)
        {
            var count = _allItems.Count(item =>
                string.Equals(item.Mod.Category, category.Id, StringComparison.Ordinal));
            GetOption(
                category.Id,
                category.Name.Resolve(LauncherLocalization.CurrentLanguage),
                count);
        }

        var unknown = _allItems.Count(item => !known.Contains(item.Mod.Category));
        if (unknown > 0)
            GetOption(UnknownCategoryKey, T("其他"), unknown);

        ObservableCollectionReconciler.Reconcile(Categories, desired);
        var selected = Categories.FirstOrDefault(option =>
                           string.Equals(option.Key, previousKey, StringComparison.Ordinal)) ??
                       Categories.FirstOrDefault();
        foreach (var option in Categories)
            option.IsSelected = ReferenceEquals(option, selected);
        _selectedCategory = selected;
        OnPropertyChanged(nameof(SelectedCategory));
    }

    private void ApplyFilters(bool resetPage = true)
    {
        var filtered = _allItems.AsEnumerable();
        if (_selectedCategory is { Key: not AllCategoryKey } category)
        {
            if (string.Equals(category.Key, UnknownCategoryKey, StringComparison.Ordinal))
            {
                var known = _categoryField.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
                filtered = filtered.Where(item => !known.Contains(item.Mod.Category));
            }
            else
            {
                filtered = filtered.Where(item => string.Equals(item.Mod.Category, category.Key, StringComparison.Ordinal));
            }
        }

        if (!_showBeta)
            filtered = filtered.Where(item => !string.Equals(item.Mod.Channel, "beta", StringComparison.OrdinalIgnoreCase));

        var query = _query.Trim();
        if (query.Length > 0)
        {
            filtered = filtered.Where(item =>
                item.Mod.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Mod.Name.Chinese.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Mod.Name.English.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Summary.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Mod.Authors.Any(author => author.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                item.Mod.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        IEnumerable<ModCatalogItemViewModel> ordered = _selectedSort.Key switch
        {
            "release" => ModCatalogOrdering.OrderByRelease(
                filtered,
                item => item.ReleaseTag,
                item => item.ReleaseSortTimeUtc,
                item => item.ModId,
                item => item.ArtifactId,
                item => item.Artifact,
                item => item.Title),
            "name" => filtered.OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.ModId, StringComparer.Ordinal),
            "size" => filtered.OrderBy(item => item.Artifact.Size)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase),
            _ => filtered.OrderByDescending(item => item.Mod.UpdatedAtUtc)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
        };
        _filteredItems = ordered.ToList();
        _pageCount = Math.Max(1, (_filteredItems.Count + PageSize - 1) / PageSize);
        _pageIndex = resetPage ? 0 : Math.Clamp(_pageIndex, 0, _pageCount - 1);
        LoadCurrentPage();
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(SelectAllState));
        UpdateSelectionSummary();
    }

    private void LoadCurrentPage()
    {
        var pageItems = _filteredItems
            .Skip(_pageIndex * PageSize)
            .Take(PageSize)
            .ToList();
        ObservableCollectionReconciler.Reconcile(Items, pageItems);
        LoadVisibleIcons();
        if (_selectedItem is null || !Items.Contains(_selectedItem))
            SelectedItem = Items.FirstOrDefault();
        OnPropertyChanged(nameof(PageIndex));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(HasItems));
        FirstPageCommand.RaiseCanExecuteChanged();
        PreviousPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
        LastPageCommand.RaiseCanExecuteChanged();
        PageChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void OnItemCheckedChanged(ModCatalogItemViewModel item, bool value)
    {
        if (value)
            _checkedKeys.Add(item.Key);
        else
            _checkedKeys.Remove(item.Key);
        UpdateSelectionSummary();
        OnPropertyChanged(nameof(SelectAllState));
    }

    private void ClearSelection()
    {
        _checkedKeys.Clear();
        foreach (var item in _allItems)
            item.SetCheckedSilently(false);
        UpdateSelectionSummary();
        OnPropertyChanged(nameof(SelectAllState));
    }

    private void UpdateSelectionSummary()
    {
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(CanDownloadSelected));
        OnPropertyChanged(nameof(CanBatchAction));
        OnPropertyChanged(nameof(BatchButtonText));
        OnPropertyChanged(nameof(BatchTooltip));
        OnPropertyChanged(nameof(SelectAllState));
        ClearSelectionCommand.RaiseCanExecuteChanged();
        BatchActionCommand.RaiseCanExecuteChanged();
    }

    private void RefreshLibrarySnapshot()
    {
        _localBySha.Clear();
        foreach (var mod in Context.Mods.Mods)
        {
            if (!ModManifestEntry.TryNormalizeSha256(mod.Sha256, out var hash))
                continue;
            _localBySha.TryAdd(hash, mod);
        }

        var previousBusy = _libraryBusy;
        _libraryBusy = Context.CatalogDownloads.IsLibraryBusy;
        var selectionChanged = false;
        foreach (var item in _allItems)
        {
            if (item.IsDownloaded)
            {
                if (_checkedKeys.Remove(item.Key))
                    selectionChanged = true;
                if (item.IsChecked)
                    item.SetCheckedSilently(false);
            }

            item.RefreshState();
        }
        if (selectionChanged)
            OnPropertyChanged(nameof(SelectAllState));
        if (previousBusy != _libraryBusy || selectionChanged)
        {
            UpdateSelectionSummary();
            if (previousBusy != _libraryBusy)
                OnPropertyChanged(nameof(LibraryBusy));
        }
    }

    private void RefreshQueueState()
    {
        if (_disposed)
            return;
        _queueBusy = Context.CatalogDownloads.IsBusy;
        var records = Context.CatalogDownloads.Items;
        var previousRecords = new Dictionary<string, ModCatalogDownloadItem>(
            _queueByKey, StringComparer.Ordinal);
        _queueByKey.Clear();
        foreach (var record in records)
            _queueByKey[record.Key] = record;

        var selectionChanged = false;
        foreach (var key in _checkedKeys.ToArray())
        {
            if (_queueByKey.TryGetValue(key, out var queued) &&
                ModCatalogDownloadService.IsActiveState(queued.State))
            {
                _checkedKeys.Remove(key);
                selectionChanged = true;
            }
        }
        foreach (var item in _allItems)
        {
            if (selectionChanged)
                item.SetCheckedSilently(_checkedKeys.Contains(item.Key));
            previousRecords.TryGetValue(item.Key, out var oldRecord);
            _queueByKey.TryGetValue(item.Key, out var newRecord);
            if (!Equals(oldRecord, newRecord))
            {
                item.RefreshQueueState();
            }
        }

        var existing = QueueItems.ToDictionary(item => item.Key, StringComparer.Ordinal);
        var desired = new List<ModCatalogDownloadViewModel>(records.Count);
        foreach (var record in records)
        {
            if (!existing.TryGetValue(record.Key, out var vm))
                vm = new ModCatalogDownloadViewModel(this, record, ResolveQueueTitle(record));
            else
                vm.Update(record, ResolveQueueTitle(record));
            desired.Add(vm);
        }

        ObservableCollectionReconciler.Reconcile(QueueItems, desired);
        if (QueueItems.Count == 0 && IsQueueOpen)
            IsQueueOpen = false;
        OnPropertyChanged(nameof(HasQueueItems));
        OnPropertyChanged(nameof(ActiveQueueCount));
        OnPropertyChanged(nameof(HasActiveQueue));
        OnPropertyChanged(nameof(HasQueueBadge));
        OnPropertyChanged(nameof(QueueBadgeText));
        OnPropertyChanged(nameof(QueueBusy));
        OnPropertyChanged(nameof(QueueSummaryText));
        OnPropertyChanged(nameof(QueueButtonTooltip));
        OnPropertyChanged(nameof(QueueButtonAccessibleName));
        CancelAllCommand.RaiseCanExecuteChanged();
        ClearQueueCommand.RaiseCanExecuteChanged();
        if (selectionChanged)
        {
            OnPropertyChanged(nameof(SelectAllState));
            UpdateSelectionSummary();
        }
    }

    private string ResolveQueueTitle(ModCatalogDownloadItem record) =>
        _allItems.FirstOrDefault(item =>
            string.Equals(item.ModId, record.ModId, StringComparison.Ordinal))?.Title ?? record.ModTitle;

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        if (_disposed || Interlocked.Exchange(ref _queueRefreshPending, 1) != 0)
            return;
        Context.Dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref _queueRefreshPending, 0);
            if (!_disposed)
                RefreshQueueState();
        });
    }

    private void OnAttachmentChanged(object? sender, EventArgs e) =>
        Context.Dispatcher.Post(RefreshAttachmentStates);

    private void RefreshAttachmentStates()
    {
        if (_disposed)
            return;
        foreach (var item in _allItems)
            item.RefreshAttachmentStates();
    }

    private void OnLibraryChanged(object? sender, EventArgs e) =>
        Context.Dispatcher.Post(() =>
        {
            RefreshLibrarySnapshot();
            RefreshQueueState();
        });

    internal ModCatalogDownloadItem? GetQueueItem(string key) =>
        _queueByKey.TryGetValue(key, out var record) ? record : null;

    internal InstalledMod? FindLocal(string sha256) =>
        _localBySha.TryGetValue(sha256, out var mod) ? mod : null;

    internal ModCatalogMod? FindCatalogMod(string modId) =>
        _snapshot?.Mods.FirstOrDefault(mod => string.Equals(mod.Id, modId, StringComparison.Ordinal));

    internal string ResolveCategoryLabel(string categoryId)
    {
        var category = _categoryField.FirstOrDefault(item =>
            string.Equals(item.Id, categoryId, StringComparison.Ordinal));
        return category?.Name.Resolve(LauncherLocalization.CurrentLanguage) ?? T("其他");
    }

    public static string ResolveCategoryCode(string categoryId) => categoryId switch
    {
        "weapons" => "WPN",
        "vehicles" => "VEH",
        "maps-modes" => "MAP",
        "characters-cosmetics" => "CHR",
        "gameplay" => "SYS",
        "visual-audio" => "FX",
        "ui-qol" => "UI",
        "server-tools" => "SRV",
        _ => "MOD"
    };
    public static string ResolveCategoryCaption(string categoryId) => categoryId switch
    {
        "weapons" => "WEAPONS",
        "vehicles" => "VEHICLES",
        "maps-modes" => "MAPS",
        "characters-cosmetics" => "COSMETICS",
        "gameplay" => "GAMEPLAY",
        "visual-audio" => "VISUAL",
        "ui-qol" => "UI",
        "server-tools" => "SERVER",
        _ => "OTHER"
    };
    public static string ResolveTargetLabel(string target) => target switch
    {
        "client" => LauncherLocalization.T("客户端"),
        "server" => LauncherLocalization.T("服务端"),
        "none" => LauncherLocalization.T("手动"),
        _ => target
    };
    public static string ResolveChannelLabel(string? channel) => channel switch
    {
        "stable" => LauncherLocalization.T("稳定版"),
        "beta" => "BETA",
        null or "" => LauncherLocalization.T("未声明"),
        _ => channel
    };
    public static string ResolveMaturityLabel(string? maturity) => maturity switch
    {
        "experimental" => LauncherLocalization.T("实验性"),
        "tested" => LauncherLocalization.T("已测试"),
        "stable" => LauncherLocalization.T("稳定版"),
        null or "" => LauncherLocalization.T("未声明"),
        _ => maturity
    };
    public static string ResolveAttachmentRoleLabel(string role) => role switch
    {
        "guide" => LauncherLocalization.T("使用说明"),
        "source" => LauncherLocalization.T("源码"),
        "prompt" => LauncherLocalization.T("提示词"),
        "attribution" => LauncherLocalization.T("署名信息"),
        "checksum" => LauncherLocalization.T("校验清单"),
        _ => LauncherLocalization.T("其他资料")
    };
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        var kib = bytes / 1024d;
        if (kib < 1024d)
            return kib.ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        var mib = kib / 1024d;
        if (mib < 1024)
            return mib.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return (mib / 1024d).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }
    public static int Percent(ModCatalogDownloadItem item) =>
        item.Size <= 0 ? 0 : (int)Math.Clamp((double)item.ReceivedBytes / item.Size * 100, 0, 100);
    private static string ResolveSourceName(string sourceUrl)
    {
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri))
            return sourceUrl;
        if (uri.Host.Contains("github", StringComparison.OrdinalIgnoreCase))
            return "GitHub";
        if (uri.Host.Contains("cnb.cool", StringComparison.OrdinalIgnoreCase))
            return T("CNB 镜像");
        return uri.Host;
    }
    private void SetStatus(string message, RuntimeStatusSeverity severity)
    {
        _statusMessage = message;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(HasStatusMessage));
        OnPropertyChanged(nameof(HasStatusArea));
    }
    internal void HandleCommandError(Exception ex)
    {
        Context.Log.Error("MOD catalog command failed: " + ex.GetType().Name);
        SetStatus(T("目录操作失败，请稍后重试。"), RuntimeStatusSeverity.Error);
    }
    internal void HandleAttachmentError(Exception ex)
    {
        Context.Log.Error("MOD catalog attachment command failed: " + ex.GetType().Name);
        SetStatus(T("附件操作失败，请重试。"), RuntimeStatusSeverity.Warning);
    }
    public async Task OpenModsAsync()
    {
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.Mods).ConfigureAwait(true);
    }
    public async Task OpenSourceAsync()
    {
        if (SelectedItem is { } item)
            await OpenUrlAsync(item.SourceUrl).ConfigureAwait(true);
    }
    private async Task OpenUrlAsync(string url)
    {
        try
        {
            await Context.Dialogs.OpenUrlAsync(url).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not open a MOD catalog URL: " + ex.GetType().Name);
        }
    }

    protected override void RefreshLocalization()
    {
        var sortKey = _selectedSort.Key;
        SortOptions = BuildSortOptions();
        _selectedSort = SortOptions.FirstOrDefault(option =>
                          string.Equals(option.Key, sortKey, StringComparison.Ordinal)) ??
                      SortOptions[0];
        OnPropertyChanged(nameof(SortOptions));
        OnPropertyChanged(nameof(SelectedSort));
        foreach (var queueItem in QueueItems)
            queueItem.RefreshLocalization();
        RebuildFromSnapshot(_selectedItem?.Key);
        RefreshQueueState();
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(QueueSummaryText));
        OnPropertyChanged(nameof(SearchPlaceholder));
        OnPropertyChanged(nameof(ColumnHintText));
    }

    private static IReadOnlyList<ModCatalogSortOption> BuildSortOptions() => new[]
    {
        new ModCatalogSortOption("release", LauncherLocalization.T("按发布包")),
        new ModCatalogSortOption("recent", LauncherLocalization.T("最近更新")),
        new ModCatalogSortOption("name", LauncherLocalization.T("按名称")),
        new ModCatalogSortOption("size", LauncherLocalization.T("按大小"))
    };

    private static bool CategoriesEqual(
        IReadOnlyList<ModCatalogCategory> left,
        IReadOnlyList<ModCatalogCategory> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal) ||
                a.Order != b.Order ||
                !string.Equals(a.Name.Chinese, b.Name.Chinese, StringComparison.Ordinal) ||
                !string.Equals(a.Name.English, b.Name.English, StringComparison.Ordinal) ||
                !string.Equals(a.Description.Chinese, b.Description.Chinese, StringComparison.Ordinal) ||
                !string.Equals(a.Description.English, b.Description.English, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Context.CatalogDownloads.Changed -= OnQueueChanged;
        Context.CatalogAttachmentDownloads.Changed -= OnAttachmentChanged;
        Context.Mods.Changed -= OnLibraryChanged;
        Context.ModBuilder.Changed -= OnLibraryChanged;
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}
