using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed record BotScopeChoice(string Scope, string Display)
{
    public override string ToString() => Display;
}

public sealed record BotGroupChoice(string Group, string Display)
{
    public override string ToString() => Display;
}

public sealed class BotParameterViewModel : ObservableObject
{
    private readonly Action<BotParameterViewModel> _edited;
    private string _value;
    private double _sliderValue;
    private string _secondsText;
    private bool _isChanged;
    private bool _secondsValid = true;

    public BotParameterViewModel(BotBehaviorDefinition definition, string value, bool isChanged,
        Action<BotParameterViewModel> edited)
    {
        Definition = definition;
        _edited = edited;
        _value = value;
        _isChanged = isChanged;
        _secondsText = value;
        _sliderValue = definition.ToPosition(value);
    }

    public BotBehaviorDefinition Definition { get; }
    public string Title => T(Definition.Title);
    public string Description => T(Definition.Description);
    public string Value => _value;
    public string ValueText => Definition.Display(_value);
    /// <summary>Read-only raw control key/value shown beside the slider.</summary>
    public string ParameterText => $"{Definition.Key} = {_value}";
    public bool IsSeconds => Definition.IsSeconds;
    public bool IsChanged { get => _isChanged; private set => SetProperty(ref _isChanged, value); }
    public bool HasSecondsError => !_secondsValid;
    public string SecondsLabel => T("秒");
    public string SecondsPlaceholder => T("精确秒数");
    public string DefaultText => F("默认 {0}", Definition.Display(Definition.DefaultValue));
    public string ChangedText => IsChanged ? T("待应用") : string.Empty;

    public double SliderValue
    {
        get => _sliderValue;
        set
        {
            if (double.IsNaN(value))
                return;
            var rounded = Math.Clamp(Math.Round(value), 0, 100);
            if (Math.Abs(rounded - _sliderValue) < 0.001)
                return;
            _sliderValue = rounded;
            _value = Definition.FromPosition((int)rounded);
            _secondsText = Definition.IsSeconds ? _value : _secondsText;
            _secondsValid = true;
            IsChanged = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SecondsText));
            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(ValueText));
            OnPropertyChanged(nameof(ParameterText));
            OnPropertyChanged(nameof(ChangedText));
            OnPropertyChanged(nameof(HasSecondsError));
            _edited(this);
        }
    }

    public string SecondsText
    {
        get => _secondsText;
        set
        {
            var text = value ?? string.Empty;
            if (string.Equals(_secondsText, text, StringComparison.Ordinal))
                return;
            _secondsText = text;
            OnPropertyChanged();
            if (!Definition.IsSeconds)
                return;
            if (Definition.IsValid(text.Trim()))
            {
                _value = text.Trim();
                _secondsValid = true;
                _sliderValue = Definition.ToPosition(_value);
                IsChanged = true;
                OnPropertyChanged(nameof(Value));
                OnPropertyChanged(nameof(ValueText));
                OnPropertyChanged(nameof(ParameterText));
                OnPropertyChanged(nameof(ChangedText));
                OnPropertyChanged(nameof(HasSecondsError));
                OnPropertyChanged(nameof(SliderValue));
                _edited(this);
            }
            else
            {
                _secondsValid = false;
                OnPropertyChanged(nameof(HasSecondsError));
                _edited(this);
            }
        }
    }

    public bool IsValid => !Definition.IsSeconds || _secondsValid && Definition.IsValid(_value);

    public void AcceptSnapshot(string value, bool clearChanged)
    {
        _value = value;
        if (clearChanged)
            IsChanged = false;
        _sliderValue = Definition.ToPosition(value);
        _secondsText = value;
        _secondsValid = true;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(ParameterText));
        OnPropertyChanged(nameof(SliderValue));
        OnPropertyChanged(nameof(SecondsText));
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(ChangedText));
        OnPropertyChanged(nameof(HasSecondsError));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(ParameterText));
        OnPropertyChanged(nameof(DefaultText));
        OnPropertyChanged(nameof(ChangedText));
        OnPropertyChanged(nameof(SecondsLabel));
        OnPropertyChanged(nameof(SecondsPlaceholder));
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

/// <summary>
/// Bot behavior draft and plugin-confirmed apply/read flow. Drafts are kept per
/// scope, auto-read never overwrites edited fields and every apply/read checks
/// the host session + RCON gate before and after awaiting the plugin.
/// </summary>
public sealed class BotBehaviorViewModel : LocalizedViewModelBase
{
    private static readonly string[] ScopeOrder = { "all", "team1", "team2" };
    private BotBehaviorEditor _editor = new();
    private IReadOnlyList<BotScopeChoice> _scopeChoices = Array.Empty<BotScopeChoice>();
    private IReadOnlyList<BotGroupChoice> _groupChoices = Array.Empty<BotGroupChoice>();
    private int _selectedScopeIndex;
    private int _selectedGroupIndex;
    private ObservableCollection<BotParameterViewModel> _parameters = new();
    private string _instanceDirectory = string.Empty;
    private string _statusSource = "尚未读取局内值。进入房主对局后自动读取，修改后点击确认应用。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private bool _active;
    private bool _updating;
    private object? _currentSessionToken;
    private object? _autoReadToken;
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _pollCts;
    private int _operationVersion;
    private bool _disposed;

    public BotBehaviorViewModel(LauncherContext context)
        : base(context, PageIds.BotBehavior, "Bot 行为")
    {
        _instanceDirectory = ResolveInitialInstanceDirectory();
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, CanApply, HandleError);
        ReadCommand = new AsyncRelayCommand(ReadAsync, CanRead, HandleError);
        RestoreDefaultsCommand = new RelayCommand(RestoreDefaults, () => !_busy);
        ChooseDirectoryCommand = new AsyncRelayCommand(ChooseDirectoryAsync, () => !_busy, HandleError);
        BuildChoices();
        BuildParameters();
    }

    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand ReadCommand { get; }
    public RelayCommand RestoreDefaultsCommand { get; }
    public AsyncRelayCommand ChooseDirectoryCommand { get; }
    public string Subtitle => T("20 项行为控制 · 重启启动器恢复默认 · 确认后由游戏插件回报结果");
    public string InstanceLabel => T("服务器实例目录");
    public string ChooseDirectoryLabel => T("选择目录");
    public string ScopeLabel => T("调整范围");
    public string GroupLabel => T("行为分类");
    public string ApplyLabel => T("确认并应用");
    public string ReadLabel => T("读取局内当前值");
    public string RestoreDefaultsLabel => T("恢复默认");
    public string InstanceTooltip => T("选择 bfv.exe 所在目录；使用独立服务器实例时，选择该实例目录。插件位于此目录的 plugins 文件夹内。");
    public IReadOnlyList<BotScopeChoice> ScopeChoices { get => _scopeChoices; private set => SetProperty(ref _scopeChoices, value); }
    public IReadOnlyList<BotGroupChoice> GroupChoices { get => _groupChoices; private set => SetProperty(ref _groupChoices, value); }
    public ObservableCollection<BotParameterViewModel> Parameters { get => _parameters; private set => SetProperty(ref _parameters, value); }
    public string InstanceDirectory
    {
        get => _instanceDirectory;
        set
        {
            if (!SetProperty(ref _instanceDirectory, value ?? string.Empty))
                return;
            OnPropertyChanged(nameof(BehaviorSlidersAvailable));
            OnPropertyChanged(nameof(CanApplyNow));
            OnPropertyChanged(nameof(CanReadNow));
            RaiseCommandStates();
        }
    }
    public int SelectedScopeIndex
    {
        get => _selectedScopeIndex;
        set
        {
            if (_updating || value < 0 || value >= ScopeChoices.Count || value == _selectedScopeIndex)
                return;
            _selectedScopeIndex = value;
            BuildParameters();
            OnPropertyChanged();
        }
    }
    public int SelectedGroupIndex
    {
        get => _selectedGroupIndex;
        set
        {
            if (_updating || value < 0 || value >= GroupChoices.Count || value == _selectedGroupIndex)
                return;
            _selectedGroupIndex = value;
            BuildParameters();
            OnPropertyChanged();
        }
    }
    public string CurrentScope => ScopeChoices.Count == 0 ? "all" : ScopeChoices[Math.Clamp(_selectedScopeIndex, 0, ScopeChoices.Count - 1)].Scope;
    public string CurrentGroup => GroupChoices.Count == 0 ? string.Empty : GroupChoices[Math.Clamp(_selectedGroupIndex, 0, GroupChoices.Count - 1)].Group;
    public int PendingCount => _editor.Get(CurrentScope).Changed.Count;
    public string PendingText => F("当前范围有 {0} 项待应用", PendingCount);
    public bool Hosting => Context.IsRconAuthenticated && (Context.RoomSession.Current is not null || Context.LanSession.Current is not null);
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public bool IsBusy => _busy;
    public bool CanApplyNow => CanApply();
    public bool CanReadNow => CanRead();
    public bool HasSnapshot => _editor.Snapshot is not null;
    public bool BehaviorSlidersAvailable =>
        TryInspectInstalledPlugin()?.InstallIdentity?.HasFeature("behaviorSliders") == true;
    public string FeatureUnavailableText =>
        T("当前人机插件未安装 Bot 行为滑块适配。请在启动页更新人机插件时选择安装该功能。");
    public string SnapshotText => _editor.Snapshot is null ? T("尚未读取局内值") : T("已读取局内值");
    public string TeamsDifferentNote => T("“双方”显示全局值；标记的项表示至少一队另有覆盖，只提交修改过的项。");

    public override void OnActivated()
    {
        base.OnActivated();
        _active = true;
        StartPolling();
        CheckSessionAndAutoRead();
    }

    public override void OnDeactivated()
    {
        _active = false;
        StopPolling();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (granted)
            return;
        CancelOperation();
        StopPolling();
        _editor = new BotBehaviorEditor();
        _autoReadToken = null;
        _selectedScopeIndex = 0;
        _selectedGroupIndex = 0;
        BuildParameters();
        SetStatus("尚未读取局内值。进入房主对局后自动读取，修改后点击确认应用。", RuntimeStatusSeverity.Neutral);
        RaiseCommandStates();
    }

    public override async Task<bool> ConfirmCloseAsync()
    {
        var any = ScopeOrder.Any(scope => _editor.Get(scope).Changed.Count > 0);
        if (!any)
            return true;
        return await Context.Dialogs.ConfirmAsync(T("未应用的修改"),
            T("Bot 行为有尚未应用的修改。仍要退出？"), T("仍要退出"), T("取消"), dangerous: true).ConfigureAwait(true);
    }

    private string ResolveInitialInstanceDirectory()
    {
        var configured = Context.Settings.BotServerInstancePath?.Trim();
        if (!string.IsNullOrEmpty(configured))
            return configured;
        var gamePath = BfvLocator.NormalizeGamePath(Context.Settings.BfvPath);
        return gamePath is not null && File.Exists(gamePath) ? Path.GetDirectoryName(gamePath) ?? string.Empty : string.Empty;
    }

    private void BuildChoices()
    {
        _updating = true;
        try
        {
            ScopeChoices = ScopeOrder.Select(scope => new BotScopeChoice(scope, T(BotBehaviorCatalog.ScopeTitle(scope)))).ToList();
            var groups = BotBehaviorCatalog.All.Select(definition => definition.Group).Distinct().ToList();
            GroupChoices = groups.Select(group => new BotGroupChoice(group, T(group))).ToList();
            _selectedScopeIndex = Math.Clamp(_selectedScopeIndex, 0, Math.Max(0, ScopeChoices.Count - 1));
            _selectedGroupIndex = Math.Clamp(_selectedGroupIndex, 0, Math.Max(0, GroupChoices.Count - 1));
        }
        finally
        {
            _updating = false;
        }
    }

    private void BuildParameters()
    {
        _updating = true;
        try
        {
            var scope = CurrentScope;
            var group = CurrentGroup;
            var draft = _editor.Get(scope);
            var list = new ObservableCollection<BotParameterViewModel>();
            foreach (var definition in BotBehaviorCatalog.All.Where(definition => definition.Group == group))
            {
                if (!draft.Values.TryGetValue(definition.Key, out var value))
                    value = definition.DefaultValue;
                list.Add(new BotParameterViewModel(definition, value, draft.Changed.Contains(definition.Key), OnParameterEdited));
            }
            Parameters = list;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(PendingText));
            OnPropertyChanged(nameof(HasSnapshot));
            OnPropertyChanged(nameof(SnapshotText));
            OnPropertyChanged(nameof(CanApplyNow));
            OnPropertyChanged(nameof(CanReadNow));
        }
        finally
        {
            _updating = false;
        }
        RaiseCommandStates();
    }

    private void OnParameterEdited(BotParameterViewModel item)
    {
        if (_updating)
            return;
        var draft = _editor.Get(CurrentScope);
        if (!item.IsValid)
        {
            RaiseCommandStates();
            return;
        }
        var value = item.Definition.IsSeconds ? item.SecondsText.Trim() : item.Value;
        draft.Values[item.Definition.Key] = value;
        draft.Changed.Add(item.Definition.Key);
        item.AcceptSnapshot(value, clearChanged: false);
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(PendingText));
        RaiseCommandStates();
    }

    private bool AllDraftsValid() =>
        ScopeOrder.All(scope => _editor.Get(scope).Values.All(pair =>
            BotBehaviorCatalog.Get(pair.Key).IsValid(pair.Value)));

    private bool CanApply() =>
        BehaviorSlidersAvailable && Hosting && !_busy && PendingCount > 0 && AllDraftsValid() &&
        !string.IsNullOrWhiteSpace(InstanceDirectory) && _parameters.All(item => item.IsValid);

    private bool CanRead() =>
        BehaviorSlidersAvailable && Hosting && !_busy && !string.IsNullOrWhiteSpace(InstanceDirectory);

    private BotPluginTargetInspection? TryInspectInstalledPlugin()
    {
        var instance = InstanceDirectory.Trim();
        if (string.IsNullOrWhiteSpace(instance) || !Directory.Exists(instance))
            return null;
        try { return BotPluginInstaller.InspectTarget(instance); }
        catch { return null; }
    }

    private async Task ApplyAsync()
    {
        if (!CanApply())
            return;
        if (!AllDraftsValid())
        {
            SetStatus("秒数输入无效，请输入大于或等于 0 的有限数字。", RuntimeStatusSeverity.Warning);
            return;
        }
        await RunOperationAsync(async (bridge, token) =>
        {
            var scope = CurrentScope;
            var draft = _editor.Get(scope);
            var changed = draft.Changed.ToDictionary(key => key, key => draft.Values[key]);
            var snapshot = await bridge.ApplyAsync(scope, changed, token).ConfigureAwait(true);
            _editor.Reconcile(snapshot, scope);
            BuildParameters();
            SetStatus("游戏插件已确认应用。后续行为决策使用新参数，既有动作会在下一次决策时调整。",
                RuntimeStatusSeverity.Success);
        }, "正在等待游戏插件确认，请保持对局运行。").ConfigureAwait(true);
    }

    private async Task ReadAsync()
    {
        if (!CanRead())
            return;
        if (_editor.Get(CurrentScope).Changed.Count > 0)
        {
            if (!await Context.Dialogs.ConfirmAsync(T("读取 Bot 行为"),
                    T("读取局内值会替换当前范围尚未应用的草稿。继续？"), T("读取"), T("取消")).ConfigureAwait(true))
                return;
        }
        await RunOperationAsync(async (bridge, token) =>
        {
            var snapshot = await bridge.ReadAsync(token).ConfigureAwait(true);
            EnsureAccess(snapshot);
            _editor.Reconcile(snapshot, CurrentScope);
            BuildParameters();
            SetStatus("已读取局内当前值。“双方”显示全局值，标记的项目表示至少一队另有覆盖。",
                RuntimeStatusSeverity.Success);
        }, "正在读取局内当前值...").ConfigureAwait(true);
    }

    private void RestoreDefaults()
    {
        if (_busy)
            return;
        var scope = CurrentScope;
        var draft = _editor.Get(scope);
        foreach (var definition in BotBehaviorCatalog.All)
        {
            draft.Values[definition.Key] = definition.DefaultValue;
            draft.Changed.Add(definition.Key);
        }
        BuildParameters();
        SetStatus("当前范围的 20 项参数已恢复默认草稿。点击确认后在局内应用。", RuntimeStatusSeverity.Info);
        RaiseCommandStates();
    }

    private async Task ChooseDirectoryAsync()
    {
        var picked = await Context.Dialogs.PickFolderAsync(T("选择 BFV 游戏目录或服务器实例目录"),
            string.IsNullOrWhiteSpace(InstanceDirectory) ? null : InstanceDirectory).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(picked))
            return;
        InstanceDirectory = Path.GetFullPath(picked);
        PersistInstanceDirectory();
        CheckSessionAndAutoRead();
        RaiseCommandStates();
    }

    private void PersistInstanceDirectory()
    {
        Context.Settings.BotServerInstancePath = InstanceDirectory.Trim();
        try { Context.SaveSettings(); } catch (Exception ex) { Context.Log.Warn("Could not persist bot instance directory: " + ex.Message); }
    }

    private async Task RunOperationAsync(Func<BotBehaviorBridge, CancellationToken, Task> action, string status)
    {
        if (_busy || !Hosting)
            return;
        var hostToken = CurrentSessionToken();
        if (!CheckHostGate(hostToken))
            return;
        PersistInstanceDirectory();
        _busy = true;
        var version = Interlocked.Increment(ref _operationVersion);
        _operationCts?.Dispose();
        _operationCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _operationCts.Token;
        SetStatus(status, RuntimeStatusSeverity.Info);
        RaiseCommandStates();
        try
        {
            _contextBotLaunchSessionPrepare();
            await action(new BotBehaviorBridge(InstanceDirectory), token).ConfigureAwait(true);
            if (!CheckHostGate(hostToken) || version != _operationVersion)
                throw new OperationCanceledException();
        }
        catch (OperationCanceledException)
        {
            SetStatus("操作已取消，结果尚未确认。重新进入房主对局后读取当前值。", RuntimeStatusSeverity.Warning);
        }
        catch (TimeoutException)
        {
            SetStatus("未收到游戏插件确认，结果尚未确认。请检查实例目录、插件是否已加载，并在对局运行时读取当前值。",
                RuntimeStatusSeverity.Warning);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Bot behavior operation failed: " + ex.Message);
            SetStatus("Bot 行为操作失败。草稿已保留，请检查目录和插件后重试。", RuntimeStatusSeverity.Error);
        }
        finally
        {
            if (version == _operationVersion)
            {
                _busy = false;
                RaiseCommandStates();
            }
        }
    }

    private void _contextBotLaunchSessionPrepare()
    {
        try { Context.BotLaunchSession.Prepare(InstanceDirectory.Trim()); }
        catch (Exception ex) { Context.Log.Warn("Could not prepare the Bot behavior launch session: " + ex.Message); }
    }

    private object? CurrentSessionToken() =>
        (object?)Context.RoomSession.Current ?? Context.LanSession.Current;

    private bool CheckHostGate(object? expectedToken) =>
        Hosting && ReferenceEquals(CurrentSessionToken(), expectedToken);

    private void EnsureAccess(BotBehaviorSnapshot snapshot)
    {
        if (!Hosting)
            throw new OperationCanceledException();
    }

    private async Task AutoReadAsync()
    {
        if (_busy || !Hosting)
            return;
        var token = CurrentSessionToken();
        if (token is null || ReferenceEquals(token, _autoReadToken))
            return;
        _autoReadToken = token;
        PersistInstanceDirectory();
        _busy = true;
        var version = Interlocked.Increment(ref _operationVersion);
        _operationCts?.Dispose();
        _operationCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var cancel = _operationCts.Token;
        RaiseCommandStates();
        try
        {
            _contextBotLaunchSessionPrepare();
            var snapshot = await new BotBehaviorBridge(InstanceDirectory).ReadAsync(cancel).ConfigureAwait(true);
            if (!CheckHostGate(token) || version != _operationVersion)
                return;
            _editor.Reconcile(snapshot);
            BuildParameters();
            SetStatus("已同步局内当前值，尚未应用的分队草稿已保留。", RuntimeStatusSeverity.Info);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException)
        {
            _autoReadToken = null;
        }
        catch (Exception ex)
        {
            _autoReadToken = null;
            Context.Log.Warn("Automatic Bot behavior read failed: " + ex.Message);
        }
        finally
        {
            if (version == _operationVersion)
            {
                _busy = false;
                RaiseCommandStates();
            }
        }
    }

    private void CheckSessionAndAutoRead()
    {
        var token = CurrentSessionToken();
        if (!Hosting)
        {
            if (_busy)
                CancelOperation();
            RaiseCommandStates();
            return;
        }
        if (!ReferenceEquals(token, _currentSessionToken))
        {
            _currentSessionToken = token;
            _autoReadToken = null;
        }
        if (!ReferenceEquals(token, _autoReadToken) && !_busy && !string.IsNullOrWhiteSpace(InstanceDirectory))
            _ = AutoReadAsync();
        RaiseCommandStates();
    }

    private void StartPolling()
    {
        StopPolling();
        _pollCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    Context.Dispatcher.Post(() => { if (_active) PollGate(); });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void PollGate()
    {
        if (!Hosting && _busy)
        {
            CancelOperation();
            SetStatus("操作已取消，结果尚未确认。重新进入房主对局后读取当前值。", RuntimeStatusSeverity.Warning);
        }
        CheckSessionAndAutoRead();
    }

    private void StopPolling()
    {
        try { _pollCts?.Cancel(); } catch { }
        _pollCts?.Dispose();
        _pollCts = null;
    }

    private void CancelOperation()
    {
        Interlocked.Increment(ref _operationVersion);
        try { _operationCts?.Cancel(); } catch { }
        _busy = false;
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        ApplyCommand.RaiseCanExecuteChanged();
        ReadCommand.RaiseCanExecuteChanged();
        RestoreDefaultsCommand.RaiseCanExecuteChanged();
        ChooseDirectoryCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanApplyNow));
        OnPropertyChanged(nameof(CanReadNow));
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(Hosting));
        OnPropertyChanged(nameof(IsBusy));
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    protected override void RefreshLocalization()
    {
        var scope = CurrentScope;
        var group = CurrentGroup;
        _updating = true;
        try
        {
            BuildChoices();
            _selectedScopeIndex = ScopeChoices.ToList().FindIndex(choice => choice.Scope == scope);
            _selectedGroupIndex = GroupChoices.ToList().FindIndex(choice => choice.Group == group);
            if (_selectedScopeIndex < 0) _selectedScopeIndex = 0;
            if (_selectedGroupIndex < 0) _selectedGroupIndex = 0;
            OnPropertyChanged(nameof(ScopeChoices));
            OnPropertyChanged(nameof(GroupChoices));
            OnPropertyChanged(nameof(SelectedScopeIndex));
            OnPropertyChanged(nameof(SelectedGroupIndex));
        }
        finally
        {
            _updating = false;
        }
        BuildParameters();
        foreach (var item in Parameters)
            item.RefreshLocalization();
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Bot behavior command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync(T("Bot 行为"), T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelOperation();
        StopPolling();
        _operationCts?.Dispose();
        base.Dispose();
    }
}
