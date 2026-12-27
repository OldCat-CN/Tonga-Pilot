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

public sealed record BotParameterDetailViewModel(string Label, string ValueText, string RangeText);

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
    public string ParameterHeader => T("底层控制参数");
    public IReadOnlyList<BotParameterDetailViewModel> ParameterDetails =>
        Definition.GetParameterDetails(_value)
            .Select(detail => new BotParameterDetailViewModel(
                T(detail.Label), T(detail.ValueText), T(detail.RangeText)))
            .ToArray();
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
            OnPropertyChanged(nameof(ParameterDetails));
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
                OnPropertyChanged(nameof(ParameterDetails));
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
        OnPropertyChanged(nameof(ParameterDetails));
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
        OnPropertyChanged(nameof(ParameterDetails));
        OnPropertyChanged(nameof(ParameterHeader));
        OnPropertyChanged(nameof(DefaultText));
        OnPropertyChanged(nameof(ChangedText));
        OnPropertyChanged(nameof(SecondsLabel));
        OnPropertyChanged(nameof(SecondsPlaceholder));
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

/// <summary>
/// Bot behavior draft and plugin-confirmed apply flow. The launcher profile is
/// shared by the main menu and both host control pages. When no room exists,
/// confirmation saves the profile and the next hosted room applies it.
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
    private string _statusSource = "请调整参数后点击确认并应用。没有房间时会保存配置，下一次开服时自动应用。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private bool _updating;
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _hostApplyCts;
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
        _editor.Load(Context.BotBehaviorProfile);
        BuildChoices();
        BuildParameters();
    }

    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand ReadCommand { get; }
    public RelayCommand RestoreDefaultsCommand { get; }
    public AsyncRelayCommand ChooseDirectoryCommand { get; }
    public string Subtitle => T("20 项行为控制 · 确认后保存配置 · 下次在线或局域网开服时自动应用");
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
    public bool ShowReadCurrentButton => Hosting;
    public bool BehaviorSlidersAvailable =>
        TryInspectInstalledPlugin() is { InstanceDirectory: var instance } inspection &&
        BotPluginInstaller.SupportsBehaviorControl(Path.Combine(instance, "plugins", "Tonga-Bots"));
    public string FeatureUnavailableText =>
        T("当前人机插件未提供 Bot 行为控制，请从启动页安装支持该功能的上游版本。");
    public string TeamsDifferentNote => T("“双方”显示全局值；标记的项表示至少一队另有覆盖，只提交修改过的项。");

    public override void OnActivated()
    {
        base.OnActivated();
        RaiseCommandStates();
    }

    public override void OnDeactivated()
    {
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (granted)
            return;
        CancelOperation();
        _editor = new BotBehaviorEditor();
        _editor.Load(Context.BotBehaviorProfile);
        _selectedScopeIndex = 0;
        _selectedGroupIndex = 0;
        BuildParameters();
        SetStatus("请调整参数后点击确认并应用。没有房间时会保存配置，下一次开服时自动应用。", RuntimeStatusSeverity.Neutral);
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
            OnPropertyChanged(nameof(CanApplyNow));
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
        BehaviorSlidersAvailable && !_busy && PendingCount > 0 && AllDraftsValid() &&
        (!Hosting || !string.IsNullOrWhiteSpace(InstanceDirectory)) && _parameters.All(item => item.IsValid);

    private bool CanRead() =>
        Hosting && !_busy && !string.IsNullOrWhiteSpace(InstanceDirectory);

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
        var scope = CurrentScope;
        var draft = _editor.Get(scope);
        var changed = draft.Changed.ToDictionary(key => key, key => draft.Values[key]);
        if (!Hosting)
        {
            PersistProfile(scope, changed);
            _editor.Load(Context.BotBehaviorProfile);
            BuildParameters();
            SetStatus("Bot 行为配置已保存。下次创建在线或局域网房间时会自动应用。", RuntimeStatusSeverity.Success);
            return;
        }
        PersistProfile(scope, changed);
        await RunOperationAsync(async (bridge, token) =>
        {
            var snapshot = await bridge.ApplyAsync(scope, changed, token).ConfigureAwait(true);
            _editor.Reconcile(snapshot, scope);
            _editor.Load(Context.BotBehaviorProfile);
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
                    T("读取局内值会替换当前范围尚未应用的草稿。继续？"), T("读取"), T("取消"))
                    .ConfigureAwait(true))
                return;
        }

        await RunOperationAsync(async (bridge, token) =>
        {
            var snapshot = await bridge.ReadAsync(token).ConfigureAwait(true);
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
        SetStatus("当前范围的 20 项参数已恢复默认草稿。点击确认并应用后保存。", RuntimeStatusSeverity.Info);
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
        RaiseCommandStates();
    }

    private void PersistInstanceDirectory()
    {
        Context.Settings.BotServerInstancePath = InstanceDirectory.Trim();
        try { Context.SaveSettings(); } catch (Exception ex) { Context.Log.Warn("Could not persist bot instance directory: " + ex.Message); }
    }

    private void PersistProfile(string scope, IReadOnlyDictionary<string, string> changed)
    {
        var profile = Context.BotBehaviorProfile.Clone();
        profile.Apply(scope, changed);
        Context.SaveBotBehaviorProfile(profile);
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
            SetStatus("操作已取消，结果尚未确认。请在房间控制页再次确认并应用。", RuntimeStatusSeverity.Warning);
        }
        catch (TimeoutException)
        {
            SetStatus("未收到游戏插件确认，结果尚未确认。请检查实例目录和插件是否已加载，然后重试。",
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

    public void OnHostSessionChanged()
    {
        RaiseCommandStates();
        if (Hosting && Context.BotBehaviorProfile.IsConfigured && !string.IsNullOrWhiteSpace(InstanceDirectory))
            _ = ApplyConfiguredToHostAsync();
    }

    private async Task ApplyConfiguredToHostAsync()
    {
        if (_hostApplyCts is not null || !Hosting || !Context.BotBehaviorProfile.IsConfigured)
            return;
        PersistInstanceDirectory();
        var expected = CurrentSessionToken();
        using var local = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        _hostApplyCts = local;
        try
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                local.Token.ThrowIfCancellationRequested();
                if (!CheckHostGate(expected))
                    return;
                try
                {
                    _contextBotLaunchSessionPrepare();
                    var profile = Context.BotBehaviorProfile.Clone();
                    var bridge = new BotBehaviorBridge(InstanceDirectory);
                    await bridge.ApplyAsync("all", profile.All, local.Token).ConfigureAwait(true);
                    await ApplyConfiguredTeamAsync(profile, "team1", profile.Team1Overrides, bridge, local.Token)
                        .ConfigureAwait(true);
                    await ApplyConfiguredTeamAsync(profile, "team2", profile.Team2Overrides, bridge, local.Token)
                        .ConfigureAwait(true);
                    SetStatus("已将保存的 Bot 行为配置应用到当前房间。", RuntimeStatusSeverity.Success);
                    return;
                }
                catch (DirectoryNotFoundException) when (attempt < 7) { }
                catch (TimeoutException) when (attempt < 7) { }
                await Task.Delay(750, local.Token).ConfigureAwait(true);
            }
            SetStatus("当前房间暂未确认 Bot 行为配置，请在房间控制页点击确认并应用。", RuntimeStatusSeverity.Warning);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Automatic Bot behavior apply failed: " + ex.Message);
            SetStatus("当前房间未能自动应用 Bot 行为配置，请检查插件后重试。", RuntimeStatusSeverity.Warning);
        }
        finally
        {
            if (ReferenceEquals(_hostApplyCts, local))
                _hostApplyCts = null;
            RaiseCommandStates();
        }
    }

    private static async Task ApplyConfiguredTeamAsync(BotBehaviorProfile profile, string scope,
        IReadOnlyCollection<string> overrides, BotBehaviorBridge bridge, CancellationToken token)
    {
        if (overrides.Count == 0)
            return;
        var values = profile.ValuesFor(scope)
            .Where(pair => overrides.Contains(pair.Key, StringComparer.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (values.Count > 0)
            await bridge.ApplyAsync(scope, values, token).ConfigureAwait(true);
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
        OnPropertyChanged(nameof(ShowReadCurrentButton));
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
        try { _hostApplyCts?.Cancel(); } catch { }
        _hostApplyCts?.Dispose();
        _operationCts?.Dispose();
        base.Dispose();
    }
}
