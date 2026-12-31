using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class ModItemViewModel : ObservableObject
{
    private readonly InstalledMod _mod;
    private readonly InstalledMod? _update;
    private bool _enabled;
    private ImageSource? _icon;

    public ModItemViewModel(
        InstalledMod mod,
        int index,
        int count,
        InstalledMod? update,
        Func<bool> canEdit,
        Func<string, bool, bool> toggle,
        Action<string, int> move,
        Func<InstalledMod, Task> remove,
        Func<InstalledMod, InstalledMod, Task> applyUpdate,
        Func<Task<ImageSource?>> loadIcon)
    {
        _mod = mod;
        _update = update;
        Id = mod.Id;
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        FileName = mod.Name;
        _enabled = mod.Enabled;
        VersionText = string.IsNullOrWhiteSpace(mod.Version)
            ? LauncherLocalization.T("版本未知")
            : LauncherLocalization.F("版本 {0}", mod.Version);
        MetadataText = BuildMetadata(mod);
        UpdateText = update is null
            ? string.Empty
            : LauncherLocalization.F("发现新版本 {0}", update.Version);
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;

        Toggle = toggle;
        MoveUpCommand = new RelayCommand(() => move(Id, -1), () => canEdit() && CanMoveUp);
        MoveDownCommand = new RelayCommand(() => move(Id, 1), () => canEdit() && CanMoveDown);
        RemoveCommand = new AsyncRelayCommand(() => remove(_mod), () => canEdit());
        ApplyUpdateCommand = new AsyncRelayCommand(
            () => _update is null ? Task.CompletedTask : applyUpdate(_mod, _update),
            () => canEdit() && _update is not null);
        _ = LoadIconAsync(loadIcon);
    }

    public string Id { get; }
    public string Title { get; }
    public string FileName { get; }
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
    public bool HasUpdate => _update is not null;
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
    public string UpdateText { get; }
    public string SelectionLabel => LauncherLocalization.T("选用");
    public string MoveUpLabel => LauncherLocalization.T("上移");
    public string MoveDownLabel => LauncherLocalization.T("下移");
    public string RemoveLabel => LauncherLocalization.T("移除");
    public string ApplyUpdateLabel => LauncherLocalization.T("应用更新");
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }

    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }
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

    private static string BuildMetadata(InstalledMod mod)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Category))
            parts.Add(LauncherLocalization.F("分类：{0}", mod.Category));
        if (!string.IsNullOrWhiteSpace(mod.Author))
            parts.Add(LauncherLocalization.F("作者：{0}", mod.Author));
        parts.Add(LauncherLocalization.F("文件：{0}", mod.Name));
        return string.Join(" · ", parts);
    }
}

public sealed class BuiltModItemViewModel : ObservableObject
{
    private ImageSource? _icon;

    public BuiltModItemViewModel(BuiltModInfo mod, Func<Task<ImageSource?>> loadIcon)
    {
        Title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        FileName = mod.Name;
        VersionText = string.IsNullOrWhiteSpace(mod.Version)
            ? LauncherLocalization.T("版本未知")
            : LauncherLocalization.F("版本 {0}", mod.Version);
        StateText = LauncherLocalization.T("已构建启用");
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Category))
            parts.Add(LauncherLocalization.F("分类：{0}", mod.Category));
        if (!string.IsNullOrWhiteSpace(mod.Author))
            parts.Add(LauncherLocalization.F("作者：{0}", mod.Author));
        parts.Add(LauncherLocalization.F("文件：{0}", mod.Name));
        MetadataText = string.Join(" · ", parts);
        _ = LoadIconAsync(loadIcon);
    }

    public string Title { get; }
    public string FileName { get; }
    public string VersionText { get; }
    public string StateText { get; }
    public string MetadataText { get; }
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

    public ModsViewModel(LauncherContext context)
        : base(context, PageIds.Mods, "MOD 管理", isFeaturePage: false)
    {
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy, HandleCommandError);
        OpenModsFolderCommand = new AsyncRelayCommand(OpenModsFolderAsync, () => !IsBusy, HandleCommandError);
        BuildCommand = new AsyncRelayCommand(
            BuildAsync,
            () => !IsBusy && !Context.ModBuilder.IsBuilding && Context.Mods.GetSummary().Enabled > 0,
            HandleCommandError);
        ClearBuiltCommand = new AsyncRelayCommand(
            ClearBuiltAsync,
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

    public ObservableCollection<ModItemViewModel> Items { get; } = new();
    public ObservableCollection<BuiltModItemViewModel> BuiltMods { get; } = new();
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand OpenModsFolderCommand { get; }
    public AsyncRelayCommand BuildCommand { get; }
    public AsyncRelayCommand ClearBuiltCommand { get; }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!SetProperty(ref _busy, value))
                return;
            RaiseAllPropertiesChanged();
            RefreshItems();
        }
    }

    public bool HasItems => Items.Count > 0;
    public bool HasBuiltMods => BuiltMods.Count > 0;
    public bool HasActiveBuild => Context.ModBuilder.HasActiveBuild;
    public bool HasPendingBuildChanges => _hasPendingBuildChanges;
    public bool IsBuilding => Context.ModBuilder.IsBuilding;

    public string EmptyText => T("还没有安装 MOD。请导入 Frosty .fbmod，勾选并排序后构建。");
    public string InstalledSummaryText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            return F("已安装 {0} 个 · 已选 {1} 个", summary.Installed, summary.Enabled);
        }
    }
    public string UpdateNoticeText
    {
        get
        {
            var updates = Context.Mods.GetSummary().UpdatesAvailable;
            return updates > 0
                ? F("有 {0} 个更新版本已导入。请在对应旧版本上点击“应用更新”，再重新构建。", updates)
                : T("未发现本地已导入的新版本。MOD 在新版本导入前会保持当前版本。");
        }
    }
    public string LeftSectionLabel => T("添加的文件");
    public string BuiltSectionLabel => T("已构建启用");
    public string ImportLabel => T("导入 .fbmod");
    public string OpenFolderLabel => T("打开 MOD 文件夹");
    public string MoveUpLabel => T("上移");
    public string MoveDownLabel => T("下移");
    public string RemoveLabel => T("移除");
    public string ApplyUpdateLabel => T("应用更新");
    public string BuildLabel => T("构建所选 MOD");
    public string ClearBuiltLabel => T("停用已构建 MOD");
    public string OrderHint => T("左侧勾选即加入下一次构建，顺序即构建顺序。BFV 运行期间不能构建或应用修改。");
    public string SelectionHint => T("左侧勾选只影响下一次构建，不会直接改变右侧已构建启用的结果。");
    public string BuiltEmptyText => HasActiveBuild && _activeBuildInfo is null
        ? T("已构建记录异常，请重新构建或停用该记录。")
        : T("还没有已构建的 MOD。请在左侧勾选文件并点击“构建所选 MOD”。");
    public string BuiltSummaryText => _activeBuildInfo is null
        ? (HasActiveBuild ? T("已构建记录异常") : T("尚未构建 MOD"))
        : F("已构建启用 {0} 个 MOD", _activeBuildInfo.Mods.Count);
    public string BuiltTimeText => _activeBuildInfo is null
        ? string.Empty
        : F("构建于 {0}", _activeBuildInfo.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
    public string BuildStateText
    {
        get
        {
            var selected = Context.Mods.GetSummary().Enabled;
            if (HasActiveBuild && _activeBuildInfo is null)
                return T("已构建记录异常，请重新构建或停用该记录。");
            if (_activeBuildInfo is null)
                return selected > 0
                    ? F("已选 {0} 个 MOD，尚未构建。", selected)
                    : T("尚未构建已启用的 MOD。");
            return _hasPendingBuildChanges
                ? T("左侧有尚未构建的更改；启动时仍会加载右侧已构建版本。")
                : T("左侧选择与已构建列表一致。");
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

    private async Task BuildAsync()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (Context.ModBuilder.IsBuilding)
        {
            ShowBlocked(T("正在构建 MOD 数据，请等待完成。"));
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
            SetStatus(T("请至少选用一个 MOD 后再构建。"), RuntimeStatusSeverity.Warning);
            return;
        }
        var gamePath = BfvLocator.FindInstalled(Context.Settings.BfvPath);
        if (gamePath is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("构建 MOD"),
                T("找不到 BFV 游戏目录。请先在“设置与诊断”中选择 bfv.exe。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }

        Context.Settings.BfvPath = gamePath;
        Context.SaveSettings();
        IsBusy = true;
        SetStatus(T("正在构建所选 MOD…"), RuntimeStatusSeverity.Info);
        try
        {
            await Context.Dialogs.RunBlockingProgressAsync(
                T("正在构建所选 MOD"),
                T("正在校验 MOD 与游戏资源…"),
                progress => Context.ModBuilder.BuildAsync(
                    gamePath, selected, Context.Lifetime, progress)).ConfigureAwait(true);
            SetStatus(F("已构建并启用 {0} 个 MOD。", selected.Count), RuntimeStatusSeverity.Success);
            RefreshItems();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearBuiltAsync()
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (!Context.ModBuilder.HasActiveBuild)
            return;
        if (!await Context.Dialogs.ConfirmAsync(T("停用已构建 MOD"),
                T("停用已构建的 MOD？启动游戏将不再加载 MOD 数据，已生成的 ModData 缓存会保留。"),
                T("停用"), T("取消")).ConfigureAwait(true))
            return;

        try
        {
            Context.ModBuilder.ClearActiveBuild();
            SetStatus(T("已停用已构建 MOD。"), RuntimeStatusSeverity.Success);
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
            SetStatus(T("无法打开 MOD 文件夹。"), RuntimeStatusSeverity.Error);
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
            SetStatus(enabled ? T("已选用 MOD；重新构建后才会生效。") : T("已取消选用该 MOD。"));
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
            SetStatus(T("MOD 构建顺序已更新；重新构建后才会生效。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException)
        {
            SetStatus(ex.Message, RuntimeStatusSeverity.Error);
        }
    }

    private async Task RemoveAsync(InstalledMod mod)
    {
        if (!CanEditNow(out var reason))
        {
            ShowBlocked(reason);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("移除 MOD"),
                F("从列表中移除「{0}」？已构建的旧数据不会立即删除；下一步需要重新构建。", mod.Name),
                T("移除"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.Remove(mod.Id);
            SetStatus(F("已移除 {0}。", mod.Name));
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
                F("用「{0}」的 {1} 版本替换当前 {2} 版本？启用状态和排序位置保持不变，随后需要重新构建。",
                    newer.Title, newer.Version, target.Version),
                T("应用更新"), T("取消")).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.ApplyUpdate(target.Id, newer.Id);
            SetStatus(F("已将「{0}」更新到 {1}；请重新构建。", newer.Title, newer.Version),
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
            reason = T("正在构建 MOD 数据，请等待完成后再修改。");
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
        var items = new List<ModItemViewModel>(mods.Count);
        for (var index = 0; index < mods.Count; index++)
        {
            var mod = mods[index];
            items.Add(new ModItemViewModel(
                mod,
                index,
                mods.Count,
                Context.Mods.FindUpdate(mod),
                () => !_busy && !Context.ModBuilder.IsBuilding,
                Toggle,
                Move,
                RemoveAsync,
                ApplyUpdateAsync,
                () => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, mod.IconHash)));
        }

        Items.Clear();
        foreach (var item in items)
            Items.Add(item);

        _activeBuildInfo = Context.ModBuilder.GetActiveBuildInfo();
        BuiltMods.Clear();
        if (_activeBuildInfo is not null)
        {
            foreach (var mod in _activeBuildInfo.Mods)
                BuiltMods.Add(new BuiltModItemViewModel(mod,
                    () => ModIconImageCache.GetAsync(Context.Paths.ModIconsDirectory, mod.IconHash)));
        }

        var selected = mods.Where(mod => mod.Enabled).ToArray();
        _hasPendingBuildChanges = _activeBuildInfo is not null &&
                                  !BuiltModsMatch(selected, _activeBuildInfo.Mods);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasBuiltMods));
        OnPropertyChanged(nameof(HasActiveBuild));
        OnPropertyChanged(nameof(BuiltEmptyText));
        OnPropertyChanged(nameof(HasPendingBuildChanges));
        OnPropertyChanged(nameof(InstalledSummaryText));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(BuiltSummaryText));
        OnPropertyChanged(nameof(BuiltTimeText));
        OnPropertyChanged(nameof(BuildStateText));
        OnPropertyChanged(nameof(IsBuilding));
        BuildCommand.RaiseCanExecuteChanged();
        ClearBuiltCommand.RaiseCanExecuteChanged();
        RaiseAllPropertiesChanged();
    }

    private static bool BuiltModsMatch(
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
