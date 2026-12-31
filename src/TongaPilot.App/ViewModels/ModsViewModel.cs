using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class CatalogModItemViewModel : ObservableObject
{
    private ImageSource? _icon;

    public CatalogModItemViewModel(
        InstalledMod mod,
        InstalledMod? update,
        Func<Task<ImageSource?>> loadIcon)
    {
        Id = mod.Id;
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        VersionText = FormatVersion(mod.Version);
        MetadataText = BuildMetadata(mod);
        HasUpdate = update is not null;
        UpdateText = update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        _ = LoadIconAsync(loadIcon);
    }

    public string Id { get; }
    public string Title { get; }
    public string VersionText { get; }
    public string MetadataText { get; }
    public bool HasUpdate { get; }
    public string UpdateText { get; }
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
        parts.Add(LauncherLocalization.F("文件：{0}", mod.Name));
        return string.Join(" · ", parts);
    }

    private async Task LoadIconAsync(Func<Task<ImageSource?>> loadIcon)
    {
        try
        {
            Icon = await loadIcon().ConfigureAwait(true);
        }
        catch
        {
            Icon = null;
        }
    }
}

public sealed class ManagedModItemViewModel : ObservableObject
{
    private readonly InstalledMod _mod;
    private readonly InstalledMod? _update;
    private bool _enabled;
    private ImageSource? _icon;

    public ManagedModItemViewModel(
        InstalledMod mod,
        int index,
        int count,
        InstalledMod? update,
        ModActiveBuildInfo? activeBuild,
        Func<bool> canEdit,
        Func<string, bool, bool> toggle,
        Action<string, int> move,
        Func<InstalledMod, Task> uninstall,
        Func<InstalledMod, InstalledMod, Task> applyUpdate,
        Func<Task<ImageSource?>> loadIcon)
    {
        _mod = mod;
        _update = update;
        Id = mod.Id;
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        VersionText = CatalogModItemViewModel.FormatVersion(mod.Version);
        MetadataText = CatalogModItemViewModel.BuildMetadata(mod);
        _enabled = mod.Enabled;
        HasUpdate = update is not null;
        UpdateText = update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;

        var installed = activeBuild?.Mods.FirstOrDefault(built =>
            string.Equals(built.Id, mod.Id, StringComparison.Ordinal));
        var sameVersion = installed is not null &&
                          string.Equals(installed.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase);
        if (mod.Enabled)
        {
            if (sameVersion)
            {
                StateText = LauncherLocalization.T("已启用 · 已安装");
                StateSeverity = RuntimeStatusSeverity.Success;
            }
            else if (installed is not null)
            {
                StateText = LauncherLocalization.T("已启用 · 待重新安装");
                StateSeverity = RuntimeStatusSeverity.Warning;
            }
            else
            {
                StateText = LauncherLocalization.T("已启用 · 待安装");
                StateSeverity = RuntimeStatusSeverity.Warning;
            }
        }
        else if (sameVersion)
        {
            StateText = LauncherLocalization.T("未启用 · 已安装版本仍生效");
            StateSeverity = RuntimeStatusSeverity.Warning;
        }
        else if (installed is not null)
        {
            StateText = LauncherLocalization.T("未启用 · 旧安装版本仍生效");
            StateSeverity = RuntimeStatusSeverity.Warning;
        }
        else
        {
            StateText = LauncherLocalization.T("未启用");
            StateSeverity = RuntimeStatusSeverity.Neutral;
        }

        Toggle = toggle;
        MoveUpCommand = new RelayCommand(() => move(Id, -1), () => canEdit() && CanMoveUp);
        MoveDownCommand = new RelayCommand(() => move(Id, 1), () => canEdit() && CanMoveDown);
        UninstallCommand = new AsyncRelayCommand(() => uninstall(_mod), () => canEdit());
        ApplyUpdateCommand = new AsyncRelayCommand(
            () => _update is null ? Task.CompletedTask : applyUpdate(_mod, _update),
            () => canEdit() && _update is not null);
        _ = LoadIconAsync(loadIcon);
    }

    public string Id { get; }
    public string Title { get; }
    public string VersionText { get; }
    public string MetadataText { get; }
    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            if (!Toggle(Id, value))
            {
                OnPropertyChanged();
                return;
            }
            _enabled = value;
            OnPropertyChanged();
        }
    }
    public bool HasUpdate { get; }
    public string UpdateText { get; }
    public string StateText { get; }
    public RuntimeStatusSeverity StateSeverity { get; }
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }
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

    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand UninstallCommand { get; }
    public AsyncRelayCommand ApplyUpdateCommand { get; }

    private Func<string, bool, bool> Toggle { get; }

    private async Task LoadIconAsync(Func<Task<ImageSource?>> loadIcon)
    {
        try
        {
            Icon = await loadIcon().ConfigureAwait(true);
        }
        catch
        {
            Icon = null;
        }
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

    public ModsViewModel(LauncherContext context)
        : base(context, PageIds.Mods, "MOD 管理", isFeaturePage: false)
    {
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy, HandleCommandError);
        OpenModsFolderCommand = new AsyncRelayCommand(OpenModsFolderAsync, () => !IsBusy, HandleCommandError);
        InstallCommand = new AsyncRelayCommand(
            InstallAsync,
            () => !IsBusy && !Context.ModBuilder.IsBuilding && Context.Mods.GetSummary().Enabled > 0,
            HandleCommandError);
        ClearInstalledCommand = new AsyncRelayCommand(
            ClearInstalledAsync,
            () => !IsBusy && !Context.ModBuilder.IsBuilding && Context.ModBuilder.HasActiveBuild,
            HandleCommandError);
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
    public ObservableCollection<ManagedModItemViewModel> ManagedItems { get; } = new();
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand OpenModsFolderCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public AsyncRelayCommand ClearInstalledCommand { get; }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!SetProperty(ref _busy, value))
                return;
            RefreshItems();
            RaiseAllPropertiesChanged();
        }
    }

    public bool HasItems => CatalogItems.Count > 0;
    public bool HasManagedItems => ManagedItems.Count > 0;
    public bool HasActiveBuild => Context.ModBuilder.HasActiveBuild;
    public bool HasInstalledNames => _activeBuildInfo is { Mods.Count: > 0 };
    public bool HasPendingBuildChanges => _hasPendingBuildChanges;
    public bool IsBuilding => Context.ModBuilder.IsBuilding;
    public bool CanManage => _canManage;

    public string EmptyText => T("本地插件目录为空。请在右侧点击“导入 .fbmod”。");
    public string EmptyManagementText => T("还没有可管理的插件。请在右侧点击“导入 .fbmod”。");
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
    public string UpdateNoticeText
    {
        get
        {
            var updates = Context.Mods.GetSummary().UpdatesAvailable;
            return updates > 0
                ? F("有 {0} 个更新版本已导入。请在对应旧版本上点击“应用更新”，随后重新安装。", updates)
                : T("未发现本地已导入的新版本。");
        }
    }
    public string CatalogSectionLabel => T("本地插件目录");
    public string ManagementSectionLabel => T("插件管理");
    public string ImportLabel => T("导入 .fbmod");
    public string OpenFolderLabel => T("打开插件目录");
    public string MoveUpLabel => T("上移");
    public string MoveDownLabel => T("下移");
    public string UninstallLabel => T("卸载");
    public string ApplyUpdateLabel => T("应用更新");
    public string InstallLabel => T("安装所选 MOD");
    public string ClearInstalledLabel => T("停用已安装 MOD");
    public string DragHandleLabel => T("拖动调整顺序");
    public string OrderHint => T("左侧仅展示本地插件；在右侧启用、卸载、排序，确认后点击“安装所选 MOD”。");
    public string CatalogHint => T("本地文件只读展示；管理操作请在右侧进行。");
    public string ManagementHint => T("勾选启用；拖动行或使用箭头调整安装顺序。");
    public string InstallStateText
    {
        get
        {
            if (HasActiveBuild && _activeBuildInfo is null)
                return T("已安装记录异常，请重新安装或停用该记录。");
            if (_activeBuildInfo is null)
                return Context.Mods.GetSummary().Enabled > 0
                    ? F("已启用 {0} 个插件，尚未安装。", Context.Mods.GetSummary().Enabled)
                    : T("尚未启用插件。");
            return _hasPendingBuildChanges
                ? T("启用列表有尚未安装的更改；启动游戏仍会加载当前已安装版本。")
                : T("启用列表与已安装版本一致。");
        }
    }
    public string InstalledTimeText => _activeBuildInfo is null
        ? string.Empty
        : F("安装于 {0}", _activeBuildInfo.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
    public string InstalledNamesText
    {
        get
        {
            if (_activeBuildInfo is not { Mods.Count: > 0 })
                return string.Empty;
            return F("已安装：{0}", string.Join("、",
                _activeBuildInfo.Mods.Select(mod => string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title)));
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

    private async Task ImportAsync()
    {
        if (!EnsureCanModify())
            return;
        var paths = await Context.Dialogs.PickFilesAsync(
            T("选择 Frosty MOD"), "Frosty MOD", ".fbmod").ConfigureAwait(true);
        if (paths.Count == 0)
            return;

        IsBusy = true;
        SetStatus(T("正在导入 MOD…"), RuntimeStatusSeverity.Info);
        try
        {
            var result = await Task.Run(() => Context.Mods.Import(paths)).ConfigureAwait(true);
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

    private async Task InstallAsync()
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

        IReadOnlyList<InstalledMod> selected;
        try
        {
            selected = Context.Mods.GetEnabledMods();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            return;
        }
        if (selected.Count == 0)
        {
            SetStatus(T("请至少启用一个插件后再安装。"), RuntimeStatusSeverity.Warning);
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
                    return await Context.ModBuilder.BuildAsync(gamePath, selected, linked.Token, progress)
                        .ConfigureAwait(false);
                }).ConfigureAwait(true);
            SetStatus(F("已安装并启用 {0} 个插件。", selected.Count), RuntimeStatusSeverity.Success);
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

    private async Task ClearInstalledAsync()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (!Context.ModBuilder.HasActiveBuild)
            return;
        if (!await Context.Dialogs.ConfirmAsync(T("停用已安装 MOD"),
                T("停用当前已安装的 MOD？启动游戏将不再加载 MOD 数据，已生成的 ModData 缓存会保留。"),
                T("停用"), T("取消")).ConfigureAwait(true))
            return;

        try
        {
            Context.ModBuilder.ClearActiveBuild();
            SetStatus(T("已停用当前已安装的 MOD。"), RuntimeStatusSeverity.Success);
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
                ? T("已启用插件；重新安装后才会生效。")
                : T("已停用插件。"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException)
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
            SetStatus(T("插件顺序已更新；重新安装后才会生效。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException)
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
            SetStatus(T("插件顺序已更新；重新安装后才会生效。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
            RefreshItems();
        }
    }

    private async Task UninstallAsync(InstalledMod mod)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }

        var installedVersion = _activeBuildInfo?.Mods.Any(item =>
            string.Equals(item.Id, mod.Id, StringComparison.Ordinal)) == true;
        var message = installedVersion
            ? F("卸载本地插件「{0}」？当前已安装结果包含该插件；卸载会同时停用当前已安装结果，随后需要重新安装。", mod.Name)
            : F("卸载本地插件「{0}」？将删除启动器保存的插件副本。", mod.Name);
        if (!await Context.Dialogs.ConfirmAsync(T("卸载插件"), message,
                T("卸载"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.Remove(mod.Id);
            if (installedVersion && Context.ModBuilder.HasActiveBuild)
                Context.ModBuilder.ClearActiveBuild();
            SetStatus(installedVersion
                    ? F("已卸载 {0}，并停用了当前已安装结果。", mod.Name)
                    : F("已卸载 {0}。", mod.Name),
                RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ApplyUpdateAsync(InstalledMod target, InstalledMod newer)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("应用 MOD 更新"),
                F("用「{0}」的 {1} 版本替换当前 {2} 版本？启用状态和排序位置保持不变，随后需要重新安装。",
                    newer.Title, newer.Version, target.Version),
                T("应用更新"), T("取消")).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.ApplyUpdate(target.Id, newer.Id);
            SetStatus(F("已将「{0}」更新到 {1}；请重新安装。", newer.Title, newer.Version),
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
        _activeBuildInfo = Context.ModBuilder.GetActiveBuildInfo();
        var catalog = new List<CatalogModItemViewModel>(mods.Count);
        var managed = new List<ManagedModItemViewModel>(mods.Count);
        for (var index = 0; index < mods.Count; index++)
        {
            var mod = mods[index];
            var update = Context.Mods.FindUpdate(mod);
            catalog.Add(new CatalogModItemViewModel(mod, update,
                () => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, mod.IconHash)));
            managed.Add(new ManagedModItemViewModel(
                mod,
                index,
                mods.Count,
                update,
                _activeBuildInfo,
                () => !_busy && !Context.ModBuilder.IsBuilding,
                Toggle,
                Move,
                UninstallAsync,
                ApplyUpdateAsync,
                () => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, mod.IconHash)));
        }

        CatalogItems.Clear();
        foreach (var item in catalog)
            CatalogItems.Add(item);
        ManagedItems.Clear();
        foreach (var item in managed)
            ManagedItems.Add(item);

        var selected = mods.Where(mod => mod.Enabled).ToArray();
        _hasPendingBuildChanges = _activeBuildInfo is not null &&
                                  !InstalledModsMatch(selected, _activeBuildInfo.Mods);
        _canManage = !_busy && !Context.ModBuilder.IsBuilding && BfvLocator.FindRunning() is null;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasManagedItems));
        OnPropertyChanged(nameof(HasActiveBuild));
        OnPropertyChanged(nameof(HasInstalledNames));
        OnPropertyChanged(nameof(HasPendingBuildChanges));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CatalogSummaryText));
        OnPropertyChanged(nameof(ManagedSummaryText));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(InstallStateText));
        OnPropertyChanged(nameof(InstalledTimeText));
        OnPropertyChanged(nameof(InstalledNamesText));
        OnPropertyChanged(nameof(IsBuilding));
        InstallCommand.RaiseCanExecuteChanged();
        ClearInstalledCommand.RaiseCanExecuteChanged();
        RaiseAllPropertiesChanged();
    }

    private static bool InstalledModsMatch(
        IReadOnlyList<InstalledMod> selected,
        IReadOnlyList<BuiltModInfo> built)
    {
        if (selected.Count != built.Count)
            return false;
        for (var index = 0; index < selected.Count; index++)
        {
            if (!string.Equals(selected[index].Id, built[index].Id, StringComparison.Ordinal) ||
                !string.Equals(selected[index].Sha256, built[index].Sha256, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private void OnModsChanged(object? sender, EventArgs e) =>
        Context.Dispatcher.Post(() =>
        {
            RefreshItems();
            RaiseAllPropertiesChanged();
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
