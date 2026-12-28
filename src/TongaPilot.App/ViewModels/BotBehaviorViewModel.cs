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

public sealed class BotGroupTabViewModel : ObservableObject
{
    private readonly string _titleSource;
    private readonly Action<BotGroupTabViewModel> _select;
    private bool _isSelected;

    public BotGroupTabViewModel(int index, string titleSource, int count, Action<BotGroupTabViewModel> select)
    {
        Index = index;
        _titleSource = titleSource;
        Count = count;
        _select = select;
        SelectCommand = new RelayCommand(() => _select(this));
    }

    public int Index { get; }
    public int Count { get; }
    public string Title => T(_titleSource);
    public string CountText => Count.ToString(CultureInfo.InvariantCulture);
    public RelayCommand SelectCommand { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public void RefreshLocalization() => OnPropertyChanged(nameof(Title));

    private static string T(string source) => LauncherLocalization.T(source);
}

public sealed class BotParameterViewModel : ObservableObject
{
    private readonly Action<BotParameterViewModel> _edited;
    private readonly string _currentValue;
    private string _value;
    private double _sliderValue;
    private string _secondsText;
    private bool _isChanged;
    private bool _secondsValid = true;

    public BotParameterViewModel(BotBehaviorDefinition definition, string currentValue, string value, bool isChanged,
        bool isMixed, bool isTeamIndependent, Action<BotParameterViewModel> edited)
    {
        Definition = definition;
        _edited = edited;
        _currentValue = currentValue;
        _value = value;
        _isChanged = isChanged;
        IsMixed = isMixed;
        IsTeamIndependent = isTeamIndependent;
        _secondsText = value;
        _sliderValue = definition.ToPosition(value);
    }

    public BotBehaviorDefinition Definition { get; }
    public string Title => T(Definition.Title);
    public string Description => T(Definition.Description);
    public string Value => _value;
    public string CurrentValue => _currentValue;
    public bool IsMixed { get; }
    public bool IsTeamIndependent { get; }
    public string CurrentValueText => IsMixed ? "—" : Definition.DisplayCompact(_currentValue);
    public string CurrentValueNote => IsMixed ? T("双方不一致") : IsTeamIndependent ? T("本队独立") : string.Empty;
    public bool HasCurrentValueNote => IsMixed || IsTeamIndependent;
    public double CurrentValueFontSize => Definition.IsOrder ? 16 : 26;
    public double DraftValueFontSize => Definition.IsOrder ? 16 : 26;
    public string ValueText => Definition.Display(_value);
    public string DraftValueText => Definition.DisplayCompact(_value);
    public string EffectText => IsMixed
        ? T("双方当前值不同，保存后按右侧目标统一")
        : T(Definition.GetEffectSource(_currentValue, _value));
    public string CurrentValueLabel => T("当前值");
    public string DraftValueLabel => T("调整后");
    public string PendingLabel => T("待保存");
    public string AfterSaveText => IsMixed
        ? F("保存后双方 → {0}", DraftValueText)
        : F("保存后 → {0}", DraftValueText);
    public string DraftStateLabel => IsChanged ? PendingLabel : IsMixed ? T("统一为") : DraftValueLabel;
    public string DefaultText => F("默认 {0}", Definition.Display(Definition.DefaultValue));
    public string SecondsLabel => T("秒");
    public string SecondsPlaceholder => T("精确秒数");
    public string SecondsErrorHint => T("请输入大于或等于 0 的有限秒数。");
    public bool IsSeconds => Definition.IsSeconds;
    public bool MatchesCurrent => Definition.ValuesEquivalent(_currentValue, _value);
    public bool IsChanged { get => _isChanged; private set => SetProperty(ref _isChanged, value); }
    public bool HasSecondsError => !_secondsValid;
    public string ChangedText => IsChanged ? PendingLabel : string.Empty;

    public string DeltaText
    {
        get
        {
            if (IsMixed || !Definition.IsPlainPercent ||
                !int.TryParse(_currentValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var current) ||
                !int.TryParse(_value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var draft))
                return string.Empty;
            var delta = draft - current;
            return delta switch
            {
                > 0 => "+" + delta.ToString(CultureInfo.InvariantCulture),
                < 0 => "−" + Math.Abs(delta).ToString(CultureInfo.InvariantCulture),
                _ => string.Empty
            };
        }
    }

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
            NotifyDraftChanged();
            OnPropertyChanged(nameof(SecondsText));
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
                OnPropertyChanged(nameof(SliderValue));
                NotifyDraftChanged();
                OnPropertyChanged(nameof(HasSecondsError));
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

    public void AcceptSnapshot(string value, bool clearChanged, bool preserveChanged = false)
    {
        _value = value;
        IsChanged = !clearChanged && (preserveChanged || !Definition.ValuesEquivalent(_currentValue, value));
        _sliderValue = Definition.ToPosition(value);
        _secondsText = value;
        _secondsValid = true;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(SliderValue));
        OnPropertyChanged(nameof(SecondsText));
        OnPropertyChanged(nameof(HasSecondsError));
        NotifyDraftChanged();
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(EffectText));
        OnPropertyChanged(nameof(CurrentValueLabel));
        OnPropertyChanged(nameof(DraftValueLabel));
        OnPropertyChanged(nameof(PendingLabel));
        OnPropertyChanged(nameof(CurrentValueText));
        OnPropertyChanged(nameof(CurrentValueNote));
        OnPropertyChanged(nameof(HasCurrentValueNote));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(DraftValueText));
        OnPropertyChanged(nameof(AfterSaveText));
        OnPropertyChanged(nameof(DraftStateLabel));
        OnPropertyChanged(nameof(DefaultText));
        OnPropertyChanged(nameof(SecondsLabel));
        OnPropertyChanged(nameof(SecondsPlaceholder));
        OnPropertyChanged(nameof(SecondsErrorHint));
        OnPropertyChanged(nameof(ChangedText));
    }

    private void NotifyDraftChanged()
    {
        OnPropertyChanged(nameof(CurrentValueText));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(DraftValueText));
        OnPropertyChanged(nameof(AfterSaveText));
        OnPropertyChanged(nameof(DraftStateLabel));
        OnPropertyChanged(nameof(EffectText));
        OnPropertyChanged(nameof(DeltaText));
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(ChangedText));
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
    private readonly Dictionary<string, Dictionary<string, string>> _currentValues = new(StringComparer.Ordinal);
    private BotBehaviorEditor _editor = new();
    private IReadOnlyList<BotScopeChoice> _scopeChoices = Array.Empty<BotScopeChoice>();
    private int _selectedScopeIndex;
    private IReadOnlyList<BotGroupTabViewModel> _groupTabs = Array.Empty<BotGroupTabViewModel>();
    private IReadOnlyList<BotParameterViewModel> _visibleParameters = Array.Empty<BotParameterViewModel>();
    private int _selectedGroupIndex;
    private IReadOnlyList<BotParameterViewModel> _strategicParameters = Array.Empty<BotParameterViewModel>();
    private IReadOnlyList<BotParameterViewModel> _combatParameters = Array.Empty<BotParameterViewModel>();
    private IReadOnlyList<BotParameterViewModel> _supportParameters = Array.Empty<BotParameterViewModel>();
    private IReadOnlyList<BotParameterViewModel> _spawnParameters = Array.Empty<BotParameterViewModel>();
    private string _instanceDirectory = string.Empty;
    private string _statusSource = "调整后点击「保存并应用」。没有房间时只保存配置，下次开服自动生效。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _busy;
    private bool _updating;
    private bool _hasLiveSnapshot;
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
        DiscardCommand = new RelayCommand(DiscardChanges, () => !_busy && PendingCount > 0);
        _editor.Load(Context.BotBehaviorProfile);
        SetCurrentValuesFromProfile();
        GroupTabs = BotBehaviorCatalog.All.GroupBy(definition => definition.Group)
            .Select((group, index) => new BotGroupTabViewModel(index, group.Key, group.Count(), SelectGroup))
            .ToList();
        BuildChoices();
        BuildParameters();
    }

    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand ReadCommand { get; }
    public RelayCommand RestoreDefaultsCommand { get; }
    public RelayCommand DiscardCommand { get; }
    public string OverviewLabel => F("全部 {0} 项 · {1} 类同屏", BotBehaviorCatalog.All.Count, 4);
    public string InstanceLabel => T("服务器实例目录");
    public string ScopeLabel => T("调整范围");
    public string ApplyLabel => T("保存并应用");
    public string ReadLabel => T("读取局内当前值");
    public string RestoreDefaultsLabel => T("恢复默认");
    public string DiscardLabel => T("放弃更改");
    public string CurrentSourceLabel => T("当前值来源");
    public string CurrentPaneTitle => T("当前值");
    public string CurrentLiveTag => T("实时");
    public string DraftPaneTitle => T("调整");
    public string DraftPaneTag => T("草稿");
    public string DraftPaneNote => CurrentScope switch
    {
        "team1" => T("拖动滑块只修改草稿；保存后仅应用到队伍 1"),
        "team2" => T("拖动滑块只修改草稿；保存后仅应用到队伍 2"),
        "all" when VisibleParameters.Any(item => item.IsMixed) =>
            T("拖动滑块只修改草稿；保存后会把双方统一到目标值"),
        _ => T("拖动滑块只修改草稿，保存后才会生效")
    };
    public string DraftHintText => T("当前值在保存前保持不变");
    public string PendingSummary => F("{0} 项待保存", PendingCount);
    public string CurrentSourceText => !Hosting
        ? T("已保存配置")
        : _hasLiveSnapshot ? T("已读取局内当前值") : T("尚未读取局内当前值");
    public string StrategicTitle => T("战略与协同");
    public string CombatTitle => T("战斗与生存");
    public string SupportTitle => T("支援与载具");
    public string SpawnTitle => T("出生与命令");
    public string StrategicCountText => F("{0} 项", StrategicParameters.Count);
    public string CombatCountText => F("{0} 项", CombatParameters.Count);
    public string SupportCountText => F("{0} 项", SupportParameters.Count);
    public string SpawnCountText => F("{0} 项", SpawnParameters.Count);
    public IReadOnlyList<BotScopeChoice> ScopeChoices { get => _scopeChoices; private set => SetProperty(ref _scopeChoices, value); }
    public IReadOnlyList<BotGroupTabViewModel> GroupTabs { get => _groupTabs; private set => SetProperty(ref _groupTabs, value); }
    public IReadOnlyList<BotParameterViewModel> VisibleParameters { get => _visibleParameters; private set => SetProperty(ref _visibleParameters, value); }
    public int SelectedGroupIndex => _selectedGroupIndex;
    public IReadOnlyList<BotParameterViewModel> StrategicParameters { get => _strategicParameters; private set => SetProperty(ref _strategicParameters, value); }
    public IReadOnlyList<BotParameterViewModel> CombatParameters { get => _combatParameters; private set => SetProperty(ref _combatParameters, value); }
    public IReadOnlyList<BotParameterViewModel> SupportParameters { get => _supportParameters; private set => SetProperty(ref _supportParameters, value); }
    public IReadOnlyList<BotParameterViewModel> SpawnParameters { get => _spawnParameters; private set => SetProperty(ref _spawnParameters, value); }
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
            OnPropertyChanged(nameof(ScopeComboWidth));
        }
    }
    public string CurrentScope => ScopeChoices.Count == 0 ? "all" : ScopeChoices[Math.Clamp(_selectedScopeIndex, 0, ScopeChoices.Count - 1)].Scope;
    public double ScopeComboWidth => CurrentScope == "all" ? 120 : 200;
    public int PendingCount => _editor.Get(CurrentScope).Changed.Count;
    public bool HasPendingChanges => PendingCount > 0;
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
        SetCurrentValuesFromProfile();
        _hasLiveSnapshot = false;
        _selectedScopeIndex = 0;
        _selectedGroupIndex = 0;
        BuildParameters();
        SetStatus("调整后点击「保存并应用」。没有房间时只保存配置，下次开服自动生效。", RuntimeStatusSeverity.Neutral);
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
        ScopeChoices = ScopeOrder.Select(scope => new BotScopeChoice(scope, T(BotBehaviorCatalog.ScopeTitle(scope)))).ToList();
        _selectedScopeIndex = Math.Clamp(_selectedScopeIndex, 0, Math.Max(0, ScopeChoices.Count - 1));
    }

    private void SelectGroup(BotGroupTabViewModel tab)
    {
        if (tab.Index < 0 || tab.Index >= GroupTabs.Count)
            return;
        _selectedGroupIndex = tab.Index;
        RefreshVisibleParameters();
    }

    private void RefreshVisibleParameters()
    {
        _selectedGroupIndex = Math.Clamp(_selectedGroupIndex, 0, Math.Max(0, GroupTabs.Count - 1));
        for (var index = 0; index < GroupTabs.Count; index++)
            GroupTabs[index].IsSelected = index == _selectedGroupIndex;
        VisibleParameters = _selectedGroupIndex switch
        {
            1 => CombatParameters,
            2 => SupportParameters,
            3 => SpawnParameters,
            _ => StrategicParameters
        };
        OnPropertyChanged(nameof(SelectedGroupIndex));
        OnPropertyChanged(nameof(DraftPaneNote));
    }

    private void BuildParameters()
    {
        _updating = true;
        try
        {
            var scope = CurrentScope;
            var draft = _editor.Get(scope);
            var current = _currentValues[scope];
            var team1 = _currentValues["team1"];
            var team2 = _currentValues["team2"];
            var all = _currentValues["all"];
            var items = BotBehaviorCatalog.All.Select(definition =>
            {
                if (!draft.Values.TryGetValue(definition.Key, out var value))
                    value = definition.DefaultValue;
                var currentValue = current.TryGetValue(definition.Key, out var confirmed) ? confirmed : definition.DefaultValue;
                var isMixed = false;
                var isTeamIndependent = false;
                if (scope == "all")
                {
                    var team1Value = team1.TryGetValue(definition.Key, out var first) ? first : definition.DefaultValue;
                    var team2Value = team2.TryGetValue(definition.Key, out var second) ? second : definition.DefaultValue;
                    isMixed = !definition.ValuesEquivalent(team1Value, team2Value);
                    if (isMixed)
                    {
                        currentValue = all.TryGetValue(definition.Key, out var global) ? global : definition.DefaultValue;
                    }
                    else
                    {
                        currentValue = team1Value;
                        if (!draft.Changed.Contains(definition.Key))
                            value = team1Value;
                    }
                }
                else
                {
                    var globalValue = all.TryGetValue(definition.Key, out var global) ? global : definition.DefaultValue;
                    isTeamIndependent = !definition.ValuesEquivalent(currentValue, globalValue);
                }
                return new BotParameterViewModel(definition, currentValue, value,
                    draft.Changed.Contains(definition.Key), isMixed, isTeamIndependent, OnParameterEdited);
            }).ToList();
            StrategicParameters = items.Where(item => item.Definition.Group == "战略与协同").ToList();
            CombatParameters = items.Where(item => item.Definition.Group == "战斗与生存").ToList();
            SupportParameters = items.Where(item => item.Definition.Group == "支援与载具").ToList();
            SpawnParameters = items.Where(item => item.Definition.Group == "出生与命令").ToList();
            RefreshVisibleParameters();
            OnPropertyChanged(nameof(StrategicCountText));
            OnPropertyChanged(nameof(CombatCountText));
            OnPropertyChanged(nameof(SupportCountText));
            OnPropertyChanged(nameof(SpawnCountText));
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(PendingSummary));
            OnPropertyChanged(nameof(HasPendingChanges));
            OnPropertyChanged(nameof(CanApplyNow));
            OnPropertyChanged(nameof(CurrentSourceText));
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
            SetStatus("秒数输入无效，请输入大于或等于 0 的有限数字。", RuntimeStatusSeverity.Warning);
            RaiseCommandStates();
            return;
        }
        var value = item.Definition.IsSeconds ? item.SecondsText.Trim() : item.Value;
        draft.Values[item.Definition.Key] = value;
                if (!item.IsMixed && item.MatchesCurrent)
                    draft.Changed.Remove(item.Definition.Key);
                else
                    draft.Changed.Add(item.Definition.Key);
                item.AcceptSnapshot(value, clearChanged: false, preserveChanged: item.IsMixed);
        SetStatus("草稿已更新，尚未保存。", RuntimeStatusSeverity.Info);
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(HasPendingChanges));
        RaiseCommandStates();
    }

    private bool AllDraftsValid() =>
        ScopeOrder.All(scope => _editor.Get(scope).Values.All(pair =>
            BotBehaviorCatalog.Get(pair.Key).IsValid(pair.Value)));

    private bool CanApply() =>
        BehaviorSlidersAvailable && !_busy && PendingCount > 0 && AllDraftsValid() &&
        (!Hosting || !string.IsNullOrWhiteSpace(InstanceDirectory)) && ParametersAllValid();

    private bool ParametersAllValid() =>
        StrategicParameters.All(item => item.IsValid) && CombatParameters.All(item => item.IsValid) &&
        SupportParameters.All(item => item.IsValid) && SpawnParameters.All(item => item.IsValid);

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
            _editor.Get(scope).Changed.Clear();
            SetCurrentValuesFromProfile();
            _hasLiveSnapshot = false;
            BuildParameters();
            SetStatus("Bot 行为配置已保存。下次创建在线或局域网房间时会自动应用。", RuntimeStatusSeverity.Success);
            return;
        }
        PersistProfile(scope, changed);
        await RunOperationAsync(async (bridge, token) =>
        {
            var snapshot = await bridge.ApplyAsync(scope, changed, token).ConfigureAwait(true);
            _editor.Reconcile(snapshot, scope);
            SetCurrentValuesFromSnapshot(snapshot);
            _hasLiveSnapshot = true;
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
            SetCurrentValuesFromSnapshot(snapshot);
            _hasLiveSnapshot = true;
            BuildParameters();
            SetStatus("已读取局内当前值。双方不一致的参数不显示当前值，切换范围可查看各队当前值。",
                RuntimeStatusSeverity.Success);
        }, "正在读取局内当前值...").ConfigureAwait(true);
    }

    private void DiscardChanges()
    {
        if (_busy)
            return;
        var scope = CurrentScope;
        var draft = _editor.Get(scope);
        draft.Changed.Clear();
        var current = _currentValues[scope];
        foreach (var definition in BotBehaviorCatalog.All)
            draft.Values[definition.Key] = current.TryGetValue(definition.Key, out var value) ? value : definition.DefaultValue;
        BuildParameters();
        SetStatus("已放弃当前范围未保存的更改。", RuntimeStatusSeverity.Info);
        RaiseCommandStates();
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
            if (DefaultDiffersFromCurrent(scope, definition))
                draft.Changed.Add(definition.Key);
            else
                draft.Changed.Remove(definition.Key);
        }
        BuildParameters();
        SetStatus(draft.Changed.Count == 0
                ? "当前范围已是默认值，没有需要保存的修改。"
                : "已恢复当前范围的默认草稿；需要保存的项已标为待保存。",
            RuntimeStatusSeverity.Info);
        RaiseCommandStates();
    }

    private bool DefaultDiffersFromCurrent(string scope, BotBehaviorDefinition definition)
    {
        var team1 = _currentValues["team1"][definition.Key];
        var team2 = _currentValues["team2"][definition.Key];
        if (scope == "all")
        {
            if (!definition.ValuesEquivalent(team1, team2))
                return true;
            return !definition.ValuesEquivalent(team1, definition.DefaultValue);
        }
        return !definition.ValuesEquivalent(_currentValues[scope][definition.Key], definition.DefaultValue);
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
            SetStatus("操作已取消，结果尚未确认。请在房间控制页再次保存并应用。", RuntimeStatusSeverity.Warning);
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
        if (!Hosting)
        {
            _hasLiveSnapshot = false;
            SetCurrentValuesFromProfile();
            BuildParameters();
        }
        RaiseCommandStates();
        OnPropertyChanged(nameof(CurrentSourceText));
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
                    SetCurrentValuesFromProfile();
                    _hasLiveSnapshot = true;
                    BuildParameters();
                    SetStatus("已将保存的 Bot 行为配置应用到当前房间。", RuntimeStatusSeverity.Success);
                    return;
                }
                catch (DirectoryNotFoundException) when (attempt < 7) { }
                catch (TimeoutException) when (attempt < 7) { }
                await Task.Delay(750, local.Token).ConfigureAwait(true);
            }
            SetStatus("当前房间暂未确认 Bot 行为配置，请在房间控制页点击保存并应用。", RuntimeStatusSeverity.Warning);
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

    private void SetCurrentValuesFromProfile()
    {
        foreach (var scope in ScopeOrder)
        {
            var source = Context.BotBehaviorProfile.ValuesFor(scope);
            _currentValues[scope] = BotBehaviorCatalog.All.ToDictionary(definition => definition.Key,
                definition => source.TryGetValue(definition.Key, out var value) ? value : definition.DefaultValue,
                StringComparer.Ordinal);
        }
    }

    private void SetCurrentValuesFromSnapshot(BotBehaviorSnapshot snapshot)
    {
        foreach (var scope in ScopeOrder)
            _currentValues[scope] = BotBehaviorCatalog.All.ToDictionary(definition => definition.Key,
                definition => snapshot.Value(scope, definition.Key), StringComparer.Ordinal);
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
        DiscardCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanApplyNow));
        OnPropertyChanged(nameof(CanReadNow));
        OnPropertyChanged(nameof(ShowReadCurrentButton));
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(Hosting));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CurrentSourceText));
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
        _updating = true;
        try
        {
            BuildChoices();
            _selectedScopeIndex = ScopeChoices.ToList().FindIndex(choice => choice.Scope == scope);
            if (_selectedScopeIndex < 0) _selectedScopeIndex = 0;
            OnPropertyChanged(nameof(ScopeChoices));
            OnPropertyChanged(nameof(SelectedScopeIndex));
        }
        finally
        {
            _updating = false;
        }
        foreach (var tab in GroupTabs)
            tab.RefreshLocalization();
        BuildParameters();
        foreach (var item in StrategicParameters.Concat(CombatParameters).Concat(SupportParameters).Concat(SpawnParameters))
            item.RefreshLocalization();
        OnPropertyChanged(nameof(OverviewLabel));
        OnPropertyChanged(nameof(InstanceLabel));
        OnPropertyChanged(nameof(ScopeLabel));
        OnPropertyChanged(nameof(ApplyLabel));
        OnPropertyChanged(nameof(ReadLabel));
        OnPropertyChanged(nameof(RestoreDefaultsLabel));
        OnPropertyChanged(nameof(DiscardLabel));
        OnPropertyChanged(nameof(CurrentSourceLabel));
        OnPropertyChanged(nameof(CurrentPaneTitle));
        OnPropertyChanged(nameof(CurrentLiveTag));
        OnPropertyChanged(nameof(DraftPaneTitle));
        OnPropertyChanged(nameof(DraftPaneTag));
        OnPropertyChanged(nameof(DraftPaneNote));
        OnPropertyChanged(nameof(DraftHintText));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(CurrentSourceText));
        OnPropertyChanged(nameof(StrategicTitle));
        OnPropertyChanged(nameof(CombatTitle));
        OnPropertyChanged(nameof(SupportTitle));
        OnPropertyChanged(nameof(SpawnTitle));
        OnPropertyChanged(nameof(StrategicCountText));
        OnPropertyChanged(nameof(CombatCountText));
        OnPropertyChanged(nameof(SupportCountText));
        OnPropertyChanged(nameof(SpawnCountText));
        OnPropertyChanged(nameof(FeatureUnavailableText));
        OnPropertyChanged(nameof(StatusText));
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
