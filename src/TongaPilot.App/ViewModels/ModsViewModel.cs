using System.Collections.ObjectModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class ModItemViewModel : ObservableObject
{
    private readonly InstalledMod _mod;
    private readonly InstalledMod? _update;
    private bool _enabled;

    public ModItemViewModel(
        InstalledMod mod,
        int index,
        int count,
        InstalledMod? update,
        Func<bool> canEdit,
        Func<string, bool, bool> toggle,
        Action<string, int> move,
        Func<InstalledMod, Task> remove,
        Func<InstalledMod, InstalledMod, Task> applyUpdate)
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
    public string UpdateText { get; }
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

    private static string BuildMetadata(InstalledMod mod)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Category))
            parts.Add(mod.Category);
        if (!string.IsNullOrWhiteSpace(mod.Author))
            parts.Add(mod.Author);
        parts.Add(mod.Name);
        return string.Join(" · ", parts);
    }
}

public sealed class ModsViewModel : LocalizedViewModelBase
{
    private bool _busy;
    private string _statusMessage = string.Empty;
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;

    public ModsViewModel(LauncherContext context)
        : base(context, PageIds.Mods, "MOD 管理", isFeaturePage: false)
    {
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy, HandleCommandError);
        OpenModsFolderCommand = new AsyncRelayCommand(OpenModsFolderAsync, () => !IsBusy, HandleCommandError);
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
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand OpenModsFolderCommand { get; }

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
    public string EmptyText => T("还没有安装 MOD。请导入 Frosty .fbmod，勾选并排序后启动游戏。");
    public string SummaryText
    {
        get
        {
            var summary = Context.Mods.GetSummary();
            return F("已安装 {0} 个 · 已启用 {1} 个 · {2} 个更新可用",
                summary.Installed, summary.Enabled, summary.UpdatesAvailable);
        }
    }
    public string UpdateNoticeText
    {
        get
        {
            var updates = Context.Mods.GetSummary().UpdatesAvailable;
            return updates > 0
                ? F("有 {0} 个更新版本已导入。请在对应旧版本上点击“应用更新”。", updates)
                : T("未发现本地已导入的新版本。MOD 在新版本导入前会保持当前版本。");
        }
    }
    public string SectionLabel => T("已安装 MOD");
    public string ImportLabel => T("导入 .fbmod");
    public string OpenFolderLabel => T("打开 MOD 文件夹");
    public string MoveUpLabel => T("上移");
    public string MoveDownLabel => T("下移");
    public string RemoveLabel => T("移除");
    public string ApplyUpdateLabel => T("应用更新");
    public string EnabledLabel => T("启用");
    public string OrderHint => T("启用顺序即 MOD 加载顺序。BFV 运行期间不能应用修改。");
    public string BuildHint => Context.ModBuilder.IsBuilding
        ? T("正在构建 MOD 数据，请等待完成。")
        : T("启动游戏时，启动器会按当前启用顺序自动构建或复用 MOD 数据。");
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
            SetStatus(enabled ? T("已启用 MOD。") : T("已停用 MOD。"));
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
            SetStatus(T("MOD 顺序已更新。"));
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
                F("从列表中移除「{0}」？已生成的 MOD 数据不会立即删除。", mod.Name),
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
                F("用「{0}」的 {1} 版本替换当前 {2} 版本？启用状态和排序位置保持不变。",
                    newer.Title, newer.Version, target.Version),
                T("应用更新"), T("取消")).ConfigureAwait(true))
            return;

        IsBusy = true;
        try
        {
            Context.Mods.ApplyUpdate(target.Id, newer.Id);
            SetStatus(F("已将「{0}」更新到 {1}。", newer.Title, newer.Version), RuntimeStatusSeverity.Success);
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
                ApplyUpdateAsync));
        }

        Items.Clear();
        foreach (var item in items)
            Items.Add(item);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(BuildHint));
        RaiseAllPropertiesChanged();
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
