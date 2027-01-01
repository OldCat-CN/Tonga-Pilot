using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class AppliedModRowViewModel : ObservableObject
{
    private ImageSource? _icon;

    public AppliedModRowViewModel(
        AppliedModEntry entry,
        string sourceStateText,
        Func<AppliedModEntry, Task> showDetails,
        Action<Exception> handleError)
    {
        Entry = entry;
        SourceStateText = sourceStateText;
        ShowDetailsCommand = new AsyncRelayCommand(
            () => showDetails(Entry),
            () => true,
            handleError);
        _ = LoadIconAsync();
    }

    public AppliedModEntry Entry { get; }
    public string OrderText => Entry.Order.ToString("00", CultureInfo.InvariantCulture);
    public string Title => Entry.Title;
    public string CategoryText => Entry.Category;
    public string MetaText => LauncherLocalization.F("作者：{0} · 版本 {1}", Entry.Author, Entry.Version);
    public string HashText => "SHA-256  " + ShortHash(Entry.Sha256);
    public string SourceStateText { get; }
    public string DetailsLabel => LauncherLocalization.T("详情");
    public string AutomationDetailsLabel => LauncherLocalization.F("查看 {0} 的只读详情", Entry.Title);
    public AsyncRelayCommand ShowDetailsCommand { get; }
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

    private async Task LoadIconAsync()
    {
        Icon = await ReadOnlyModDetailsState.LoadIconAsync(Entry.IconPath).ConfigureAwait(true);
    }

    private static string ShortHash(string value) =>
        value.Length <= 18 ? value : value[..8] + "…" + value[^7..];
}

public sealed class AppliedModsViewModel : LocalizedViewModelBase
{
    private readonly List<AppliedModRowViewModel> _allRows = new();
    private readonly ObservableCollection<AppliedModRowViewModel> _visibleRows = new();
    private AppliedModListSnapshot _snapshot = new(
        AppliedModSourceKind.Unknown,
        IsKnown: false,
        Array.Empty<AppliedModEntry>(),
        DateTimeOffset.UtcNow);
    private string _query = string.Empty;
    private bool _active;
    private bool _disposed;

    public AppliedModsViewModel(LauncherContext context)
        : base(context, PageIds.AppliedMods, "当前 MOD")
    {
        Details = new ReadOnlyModDetailsState();
        Context.ModLaunch.Changed += OnModSourceChanged;
        Context.Mods.Changed += OnModSourceChanged;
        Context.ModBuilder.Changed += OnModSourceChanged;
    }

    public ReadOnlyModDetailsState Details { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public ObservableCollection<AppliedModRowViewModel> VisibleMods => _visibleRows;
    public bool HasVisibleMods => _visibleRows.Count > 0;
    public bool ShowEmptyState => ShowUnknown || (IsKnown && !HasVisibleMods);
    public bool ShowUnknown => !IsKnown;
    public bool IsKnown => _snapshot.IsKnown;
    public string PageSubtitle => T("查看当前生效的 MOD 和加载顺序。本页只读取已有清单，不修改安装、启用、排序或房间设置。");
    public string SourceCaption => T("来源");
    public string SourceName => _snapshot.SourceKind switch
    {
        AppliedModSourceKind.LoadedThisSession => T("本次启动实际加载"),
        AppliedModSourceKind.ActiveBuildFallback => T("当前已安装（未确认本次启动）"),
        _ => T("无法确定当前加载的 MOD")
    };
    public string SourceBadgeText => _snapshot.SourceKind switch
    {
        AppliedModSourceKind.LoadedThisSession => T("已确认"),
        AppliedModSourceKind.ActiveBuildFallback => T("已安装"),
        _ => T("不可用")
    };
    public RuntimeStatusSeverity SourceSeverity => _snapshot.SourceKind switch
    {
        AppliedModSourceKind.LoadedThisSession => RuntimeStatusSeverity.Success,
        AppliedModSourceKind.ActiveBuildFallback => RuntimeStatusSeverity.Info,
        _ => RuntimeStatusSeverity.Warning
    };
    public string SourceDetail => _snapshot.SourceKind switch
    {
        AppliedModSourceKind.LoadedThisSession =>
            T("来源与局域网校验使用同一份启动快照，不读取未保存草稿。"),
        AppliedModSourceKind.ActiveBuildFallback =>
            T("本次启动状态未知；显示经过校验的活动安装结果，不会修改配置。"),
        _ => T("请通过启动器启动游戏并加载 MOD 后再查看。")
    };
    public string CountText => _snapshot.SourceKind switch
    {
        AppliedModSourceKind.LoadedThisSession => F("已确认加载 {0} 个 MOD", _snapshot.Entries.Count),
        AppliedModSourceKind.ActiveBuildFallback => F("当前已安装 {0} 个 MOD", _snapshot.Entries.Count),
        _ => T("MOD 数量未知")
    };
    public string SearchPlaceholder => T("搜索标题、作者或版本");
    public string ReadOnlyNote => T("清单来自当前来源的不可变快照。未保存的启用或排序草稿不会显示在这里；“无 MOD”与“无法确定”会使用不同文案。");
    public string EmptyStateText
    {
        get
        {
            if (!IsKnown)
                return T("无法确定本次启动是否加载了 MOD。");
            if (_snapshot.Entries.Count == 0)
            {
                return _snapshot.SourceKind == AppliedModSourceKind.ActiveBuildFallback
                    ? T("当前没有可确认的活动安装结果。")
                    : T("本次启动确认未加载任何 MOD。");
            }

            return F("没有找到匹配“{0}”的 MOD。", _query.Trim());
        }
    }
    public string DetailsHeader => T("MOD 详情");
    public string DetailsCloseLabel => T("关闭详情");
    public string SearchQuery
    {
        get => _query;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_query, normalized, StringComparison.Ordinal))
                return;
            _query = normalized;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public override void OnActivated()
    {
        base.OnActivated();
        _active = true;
        Refresh();
    }

    public override void OnDeactivated()
    {
        _active = false;
        Details.Close();
        base.OnDeactivated();
    }

    protected override void RefreshLocalization()
    {
        Details.Close();
        Refresh();
    }

    private void Refresh()
    {
        _snapshot = Context.ModViews.GetAppliedMods(allowActiveBuildFallback: true);
        _allRows.Clear();
        var stateText = _snapshot.SourceKind == AppliedModSourceKind.ActiveBuildFallback
            ? T("已安装")
            : T("已加载");
        foreach (var entry in _snapshot.Entries)
        {
            _allRows.Add(new AppliedModRowViewModel(
                entry,
                stateText,
                ShowDetailsAsync,
                HandleError));
        }

        ApplyFilter();
        OnPropertyChanged(nameof(IsKnown));
        OnPropertyChanged(nameof(ShowUnknown));
        OnPropertyChanged(nameof(SourceName));
        OnPropertyChanged(nameof(SourceBadgeText));
        OnPropertyChanged(nameof(SourceSeverity));
        OnPropertyChanged(nameof(SourceDetail));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(EmptyStateText));
    }

    private void ApplyFilter()
    {
        var query = _query.Trim();
        _visibleRows.Clear();
        foreach (var row in _allRows)
        {
            if (query.Length == 0 ||
                row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                row.Entry.Author.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                row.Entry.Version.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                row.Entry.Category.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            {
                _visibleRows.Add(row);
            }
        }

        OnPropertyChanged(nameof(HasVisibleMods));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateText));
    }

    private async Task ShowDetailsAsync(AppliedModEntry entry)
    {
        try
        {
            var details = Context.ModViews.CreateDetails(entry);
            if (_snapshot.SourceKind == AppliedModSourceKind.ActiveBuildFallback &&
                string.Equals(details.StateText, T("已加载"), StringComparison.Ordinal))
            {
                details = details with { StateText = T("已安装") };
            }
            await Details.ShowAsync(details).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    private void OnModSourceChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        Context.Dispatcher.Post(() =>
        {
            if (_active && !_disposed)
            {
                Details.Close();
                Refresh();
            }
        });
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Warn("Could not display the read-only MOD details: " + ex.Message);
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Context.ModLaunch.Changed -= OnModSourceChanged;
        Context.Mods.Changed -= OnModSourceChanged;
        Context.ModBuilder.Changed -= OnModSourceChanged;
        Details.Close();
        base.Dispose();
    }
}
