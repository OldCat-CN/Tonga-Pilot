using System.ComponentModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class ServerCategoryChoice : ObservableObject
{
    private bool _isSelected;

    public ServerCategoryChoice(ServerSettingGroup group, string display, int itemCount)
    {
        Group = group;
        Display = display;
        ItemCount = itemCount;
    }

    public ServerSettingGroup Group { get; }
    public string Display { get; }
    public int ItemCount { get; }
    public string CountText => ItemCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public override string ToString() => Display;
}

public sealed class ServerRuleItem : ObservableObject
{
    private readonly Action<ServerRuleItem> _changed;
    private readonly bool _baselineBoolean;
    private readonly int _baselinePercent;
    private bool _boolValue;
    private int _percentValue;

    public ServerRuleItem(ServerSettingDefinition definition, ServerSettingsProfile profile,
        ServerSettingsProfile baseline, Action<ServerRuleItem> changed)
    {
        Definition = definition;
        _changed = changed;
        if (definition.Kind == ServerSettingValueKind.Boolean)
        {
            _boolValue = profile.GetBoolean(definition);
            _baselineBoolean = baseline.GetBoolean(definition);
        }
        else
        {
            _percentValue = profile.GetPercent(definition);
            _baselinePercent = baseline.GetPercent(definition);
        }
    }

    public ServerSettingDefinition Definition { get; }
    public string Title => LauncherLocalization.T(Definition.Label);
    public string TooltipText => $"{Definition.Key}\n{Definition.RuntimeKey ?? "—"}";
    public bool IsBoolean => Definition.Kind == ServerSettingValueKind.Boolean;
    public bool IsPercent => !IsBoolean;
    public int MaxPercent => Definition.MaxPercent;
    public double PercentMaximum => Math.Max(1, Definition.MaxPercent);
    public bool IsChanged => IsBoolean ? _boolValue != _baselineBoolean : _percentValue != _baselinePercent;
    public string StateText => IsChanged
        ? T("待保存")
        : IsBoolean
            ? (_boolValue ? T("已启用") : T("已停用"))
            : $"{_percentValue}%";
    public string RangeText => IsPercent
        ? F("范围: 0–{0}%", Definition.MaxPercent)
        : T("启用或关闭此服务器规则。");

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (SetProperty(ref _boolValue, value))
            {
                OnPropertyChanged(nameof(IsChanged));
                OnPropertyChanged(nameof(StateText));
                _changed(this);
            }
        }
    }

    public double PercentValue
    {
        get => _percentValue;
        set
        {
            if (double.IsNaN(value))
                return;
            var clamped = (int)Math.Clamp(Math.Round(value), 0, Definition.MaxPercent);
            if (clamped == _percentValue)
                return;
            _percentValue = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsChanged));
            OnPropertyChanged(nameof(StateText));
            _changed(this);
        }
    }

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(TooltipText));
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(StateText));
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

public sealed class ServerRuleSection : ObservableObject
{
    public ServerRuleSection(ServerSettingGroup group, string index, string title,
        IReadOnlyList<ServerRuleItem> items)
    {
        Group = group;
        Index = index;
        Title = title;
        Rules = items;
        BooleanRules = items.Where(item => item.IsBoolean).ToList();
        PercentRules = items.Where(item => item.IsPercent).ToList();
    }

    public ServerSettingGroup Group { get; }
    public string Index { get; }
    public string Title { get; }
    public IReadOnlyList<ServerRuleItem> Rules { get; }
    public IReadOnlyList<ServerRuleItem> BooleanRules { get; }
    public IReadOnlyList<ServerRuleItem> PercentRules { get; }
    public bool IsBoolean => PercentRules.Count == 0;
    public bool IsPercent => BooleanRules.Count == 0;
    public string KindLabel => IsPercent ? "PERCENT" : "BOOLEAN";
    public int TotalCount => Rules.Count;
    public int EnabledCount => Rules.Count(IsEnabled);
    public string EnabledText => F("{0} 启用 / {1} 项", EnabledCount, TotalCount);
    public int TwoColumnRows => IsPercent ? TotalCount : (TotalCount + 1) / 2;

    public void RefreshSummary()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(EnabledText));
    }

    public static bool IsEnabled(ServerRuleItem item) =>
        item.IsBoolean ? item.BoolValue : item.PercentValue > 0;

    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

public sealed class ServerRuleColumn : ObservableObject
{
    public ServerRuleColumn(string index, ServerRuleSection first, ServerRuleSection second)
    {
        Index = index;
        First = first;
        Second = second;
    }

    public string Index { get; }
    public string HeaderLabel => $"COLUMN {Index}";
    public ServerRuleSection First { get; }
    public ServerRuleSection Second { get; }
    public int FirstWeight => Math.Max(1, First.TwoColumnRows);
    public int SecondWeight => Math.Max(1, Second.TwoColumnRows);
    public int TotalCount => First.TotalCount + Second.TotalCount;
    public int EnabledCount => First.EnabledCount + Second.EnabledCount;
    public string SummaryText => F("{0} 启用 / {1} 项", EnabledCount, TotalCount);

    public void RefreshSummary()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(SummaryText));
    }

    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

/// <summary>
/// Shared server-rules draft, save/load/default and host-start controller used
/// by the embedded room setup panel and the standalone host-only page.
/// </summary>
public sealed class ServerRulesViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly bool _compact;
    private ServerSettingsProfile _draft;
    private ServerSettingsProfile _baselineProfile;
    private string _baselineSignature;
    private IReadOnlyList<ServerCategoryChoice> _categories = Array.Empty<ServerCategoryChoice>();
    private IReadOnlyList<ServerRuleItem> _rules = Array.Empty<ServerRuleItem>();
    private IReadOnlyList<ServerRuleItem> _booleanRules = Array.Empty<ServerRuleItem>();
    private IReadOnlyList<ServerRuleItem> _percentRules = Array.Empty<ServerRuleItem>();
    private IReadOnlyList<ServerRuleSection> _sections = Array.Empty<ServerRuleSection>();
    private ServerRuleColumn _ruleColumn1 = null!;
    private ServerRuleColumn _ruleColumn2 = null!;
    private ServerRuleColumn _ruleColumn3 = null!;
    private int _selectedCategoryIndex;
    private bool _isDirty;
    private bool _busy;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private string _runtimeStatusText = string.Empty;
    private bool _active;
    private bool _disposed;
    private CancellationTokenSource? _runtimePollCts;
    private int _tickRate = LauncherRoomProfile.DefaultTickRate;
    private bool _disablePreRound = true;
    private bool _isSpectator;
    private bool _useProxy;
    private bool _useProxyVisible = true;
    private IReadOnlyList<RefreshRateChoice> _refreshRateChoices = Array.Empty<RefreshRateChoice>();

    public ServerRulesViewModel(LauncherContext context, bool compact)
    {
        _context = context;
        _compact = compact;
        _draft = context.ServerSettingsProfile.Clone();
        _baselineProfile = _draft.Clone();
        _baselineSignature = Signature(_draft);
        _refreshRateChoices = ServerRefreshRate.HostRefreshRates
            .Select(rate => new RefreshRateChoice(rate, $"{rate} Hz"))
            .ToList();
        var launcherHost = context.RoomProfile.ToHostSettings(context.ServerSettingsProfile);
        BindLauncherValues(launcherHost);
        SaveCommand = new AsyncRelayCommand(() => SaveAsync(), () => !_busy, HandleError);
        LoadCommand = new AsyncRelayCommand(() => ReloadAsync(), () => !_busy, HandleError);
        RestoreDefaultsCommand = new AsyncRelayCommand(RestoreDefaultsAsync, () => !_busy, HandleError);
        RefreshCategories();
        RebuildRules();
        RefreshRuntimeStatus();
    }

    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand LoadCommand { get; }
    public AsyncRelayCommand RestoreDefaultsCommand { get; }

    public bool Compact => _compact;
    public string SectionTitle => T("服务器设置");
    public string SaveLabel => T("保存规则");
    public string LoadLabel => T("载入当前配置");
    public string DefaultsLabel => T("恢复默认");
    public string DirtyText => _isDirty ? T("有未保存的修改") : string.Empty;
    public bool IsDirty => _isDirty;
    public bool HasDirty => _isDirty;
    public string RuntimeStatus => _runtimeStatusText;
    public string SaveHint => _compact
        ? T("保存规则后，在房间控制页点击“开始下一回合”使配置生效。")
        : T("保存规则后，在房间控制页点击“开始下一回合”使配置生效。");
    public string PathLabel => F("启动器规则配置: {0}", _context.Paths.ServerSettingsProfilePath);
    public bool ShowFullHeader => !_compact;
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public IReadOnlyList<ServerCategoryChoice> Categories { get => _categories; private set => SetProperty(ref _categories, value); }
    public IReadOnlyList<ServerRuleItem> Rules { get => _rules; private set => SetProperty(ref _rules, value); }
    public IReadOnlyList<ServerRuleItem> BooleanRules { get => _booleanRules; private set => SetProperty(ref _booleanRules, value); }
    public IReadOnlyList<ServerRuleItem> PercentRules { get => _percentRules; private set => SetProperty(ref _percentRules, value); }
    public IReadOnlyList<ServerRuleSection> Sections { get => _sections; private set => SetProperty(ref _sections, value); }
    public bool IsRulesCategorySelected => SelectedGroup == ServerSettingGroup.Rules;
    public bool IsOtherCategorySelected => SelectedGroup == ServerSettingGroup.Other;
    public ServerSettingGroup SelectedGroup => Categories.Count == 0
        ? ServerSettingGroup.Rules
        : Categories[Math.Clamp(_selectedCategoryIndex, 0, Categories.Count - 1)].Group;
    public string TicketCountLabel => T("兵力值");
    public string RoundTimeLabel => T("回合时间");
    public string RefreshRateLabel => T("刷新率");
    public string FlagsLabel => T("模式标志");
    public string DisablePreRoundLabel => T("禁用准备阶段");
    public string SpectatorLabel => T("主持者观战");
    public string UseProxyLabel => T("使用代理");
    public bool UseProxyVisible { get => _useProxyVisible; set => SetProperty(ref _useProxyVisible, value); }
    public IReadOnlyList<RefreshRateChoice> RefreshRateChoices => _refreshRateChoices;
    public double TicketCountScale
    {
        get => _draft.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey]);
        set
        {
            if (double.IsNaN(value)) return;
            var definition = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
            var rounded = (int)Math.Clamp(Math.Round(value), 0, definition.MaxPercent);
            if (rounded == _draft.GetPercent(definition)) return;
            if (FindRule(definition.Key) is { } rule)
            {
                rule.PercentValue = rounded;
                return;
            }
            _draft.SetPercent(definition, rounded);
            MarkLauncherDirty();
            OnPropertyChanged();
            OnPropertyChanged(nameof(TicketCountText));
        }
    }
    public double RoundTimeLimit
    {
        get => _draft.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey]);
        set
        {
            if (double.IsNaN(value)) return;
            var definition = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
            var rounded = (int)Math.Clamp(Math.Round(value), 0, definition.MaxPercent);
            if (rounded == _draft.GetPercent(definition)) return;
            if (FindRule(definition.Key) is { } rule)
            {
                rule.PercentValue = rounded;
                return;
            }
            _draft.SetPercent(definition, rounded);
            MarkLauncherDirty();
            OnPropertyChanged();
            OnPropertyChanged(nameof(RoundTimeText));
        }
    }
    public string TicketCountText => $"{TicketCountScale:0} %";
    public string RoundTimeText => $"{RoundTimeLimit:0} %";
    public ServerRuleColumn RuleColumn1 { get => _ruleColumn1; private set => SetProperty(ref _ruleColumn1, value); }
    public ServerRuleColumn RuleColumn2 { get => _ruleColumn2; private set => SetProperty(ref _ruleColumn2, value); }
    public ServerRuleColumn RuleColumn3 { get => _ruleColumn3; private set => SetProperty(ref _ruleColumn3, value); }
    public int PendingRuleCount { get; private set; }
    public bool HasPendingRuleChanges => PendingRuleCount > 0;
    public string PendingSummary => PendingRuleCount == 0
        ? T("没有未保存的修改")
        : F("{0} 项待保存", PendingRuleCount);
    public string SummaryText => F("{0} 启用 · {1} 停用 · {2} 项待保存",
        _ruleColumn1.EnabledCount + _ruleColumn2.EnabledCount + _ruleColumn3.EnabledCount,
        ServerSettingsCatalog.Supported.Count -
            (_ruleColumn1.EnabledCount + _ruleColumn2.EnabledCount + _ruleColumn3.EnabledCount),
        PendingRuleCount);
    public int SelectedRefreshRateIndex
    {
        get
        {
            var index = _refreshRateChoices.ToList().FindIndex(choice => choice.Value == _tickRate);
            return index < 0 ? 0 : index;
        }
        set
        {
            if (value < 0 || value >= _refreshRateChoices.Count) return;
            var next = _refreshRateChoices[value].Value;
            if (_tickRate == next) return;
            _tickRate = next;
            MarkLauncherDirty();
            OnPropertyChanged();
        }
    }
    public int TickRate => _tickRate;
    public bool DisablePreRound { get => _disablePreRound; set { if (SetProperty(ref _disablePreRound, value)) MarkLauncherDirty(); } }
    public bool IsSpectator { get => _isSpectator; set { if (SetProperty(ref _isSpectator, value)) MarkLauncherDirty(); } }
    public bool UseProxy { get => _useProxy; set { if (SetProperty(ref _useProxy, value)) MarkLauncherDirty(); } }
    public int SelectedCategoryIndex
    {
        get => _selectedCategoryIndex;
        set
        {
            if (value < 0 || value >= Categories.Count || value == _selectedCategoryIndex)
                return;
            Categories[_selectedCategoryIndex].IsSelected = false;
            _selectedCategoryIndex = value;
            Categories[_selectedCategoryIndex].IsSelected = true;
            OnPropertyChanged();
            RefreshSelectedCategoryRules();
            OnPropertyChanged(nameof(SelectedGroup));
            OnPropertyChanged(nameof(IsRulesCategorySelected));
            OnPropertyChanged(nameof(IsOtherCategorySelected));
        }
    }

    public void OnActivated()
    {
        _active = true;
        if (!IsDirty && !string.Equals(Signature(_context.ServerSettingsProfile), _baselineSignature, StringComparison.Ordinal))
            ReloadFromContext();
        RefreshRuntimeStatus();
        StartRuntimePolling();
    }

    public void OnDeactivated()
    {
        _active = false;
        try { _runtimePollCts?.Cancel(); } catch { }
        _runtimePollCts?.Dispose();
        _runtimePollCts = null;
    }

    private void StartRuntimePolling()
    {
        try { _runtimePollCts?.Cancel(); } catch { }
        _runtimePollCts?.Dispose();
        _runtimePollCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var token = _runtimePollCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    _context.Dispatcher.Post(() =>
                    {
                        if (_active && !_disposed)
                            RefreshRuntimeStatus();
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public void RefreshRuntimeStatus()
    {
        var snapshot = _context.RuntimeSettings;
        if (snapshot is null || !snapshot.HasValues)
        {
            _runtimeStatusText = T("运行时当前设置: 尚未读取");
        }
        else
        {
            var total = ServerSettingsCatalog.Supported.Count;
            var read = 0;
            var different = new List<string>();
            foreach (var definition in ServerSettingsCatalog.Supported)
            {
                if (!snapshot.Has(definition))
                    continue;
                read++;
                bool same;
                if (definition.Kind == ServerSettingValueKind.Boolean)
                    same = snapshot.TryGetBoolean(definition, out var value) && value == _draft.GetBoolean(definition);
                else
                    same = snapshot.TryGetPercent(definition, out var percent) && percent == _draft.GetPercent(definition);
                if (!same)
                    different.Add(LauncherLocalization.T(definition.Label));
            }
            var time = snapshot.CapturedAt.ToLocalTime().ToString("HH:mm:ss");
            if (different.Count == 0)
            {
                _runtimeStatusText = F("运行时已读取 {0}/{1} 项，已读取值与本地一致（{2}）", read, total, time);
            }
            else
            {
                var names = string.Join("、", different.Take(6));
                if (different.Count > 6)
                    names += "…";
                _runtimeStatusText = F("运行时已读取 {0}/{1} 项，{2} 项与本地不同，涉及 {3}（{4}）", read, total, different.Count, names, time);
            }
            var feedback = _context.RuntimeConsoleFeedback;
            if (feedback is not null)
            {
                var suffix = feedback.IsError
                    ? F("；运行时错误: {0}", feedback.Value ?? string.Empty)
                    : F("；运行时返回: {0}{1}", feedback.Command, string.IsNullOrEmpty(feedback.Value) ? string.Empty : " " + feedback.Value);
                if (suffix.Length > 200)
                    suffix = suffix[..200];
                _runtimeStatusText += suffix;
            }
        }
        OnPropertyChanged(nameof(RuntimeStatus));
    }

    public ServerSettingsProfile BuildProfile()
    {
        var profile = _draft.Clone();
        foreach (var item in Rules)
        {
            var def = item.Definition;
            if (def.Kind == ServerSettingValueKind.Boolean)
                profile.SetBoolean(def, item.BoolValue);
            else
                profile.SetPercent(def, (int)Math.Round(item.PercentValue));
        }
        return profile;
    }

    public void BindLauncherValues(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _tickRate = ServerRefreshRate.NormalizeHostRefreshRate(host.TickRate);
        _disablePreRound = host.DisablePreRound;
        _isSpectator = host.IsSpectator;
        _useProxy = host.UseProxy;
        _draft.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], host.TicketCountScale);
        _draft.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey], host.RoundTimeLimit);
        OnPropertyChanged(nameof(SelectedRefreshRateIndex));
        OnPropertyChanged(nameof(TicketCountScale));
        OnPropertyChanged(nameof(RoundTimeLimit));
        OnPropertyChanged(nameof(TicketCountText));
        OnPropertyChanged(nameof(RoundTimeText));
        OnPropertyChanged(nameof(DisablePreRound));
        OnPropertyChanged(nameof(IsSpectator));
    }

    public void ApplyLauncherValues(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.TickRate = _tickRate;
        host.DisablePreRound = _disablePreRound;
        host.IsSpectator = _isSpectator;
        host.UseProxy = _useProxy;
        HostSettingsRuleSync.ApplyRulesToHost(_draft, host);
    }

    public void ApplyHostRuntimeOptions(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _tickRate = ServerRefreshRate.NormalizeHostRefreshRate(host.TickRate);
        _disablePreRound = host.DisablePreRound;
        _isSpectator = host.IsSpectator;
        _useProxy = host.UseProxy;
        OnPropertyChanged(nameof(SelectedRefreshRateIndex));
        OnPropertyChanged(nameof(DisablePreRound));
        OnPropertyChanged(nameof(IsSpectator));
        OnPropertyChanged(nameof(UseProxy));
    }

    /// <summary>Accepts a profile persisted by the host-creation flow as the new saved baseline.</summary>
    public void AcceptSavedProfile(ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _draft = profile.Clone();
        SetBaseline(_draft);
        RebuildRules();
        SetDirty(false);
        RefreshRuntimeStatus();
    }

    public async Task<bool> SaveAsync()
    {
        if (_busy)
            return false;
        await Task.CompletedTask.ConfigureAwait(true);
        _busy = true;
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        RestoreDefaultsCommand.RaiseCanExecuteChanged();
        try
        {
            var profile = BuildProfile();
            _context.SaveServerSettingsProfile(profile);
            var room = _context.RoomProfile.Clone();
            room.TickRate = _tickRate;
            room.DisablePreRound = _disablePreRound;
            room.IsSpectator = _isSpectator;
            room.UseProxy = _useProxy;
            _context.SaveRoomProfile(room);
            _draft = profile.Clone();
            SetBaseline(_draft);
            RebuildRules();
            SetDirty(false);
            SetStatus("已保存规则到启动器配置。", RuntimeStatusSeverity.Success);
            RefreshRuntimeStatus();
            return true;
        }
        catch (Exception ex)
        {
            _context.Log.Error("Could not save server rules: " + ex.Message);
            SetStatus("保存服务器规则失败。", RuntimeStatusSeverity.Error);
            return false;
        }
        finally
        {
            _busy = false;
            RaiseCommandStates();
        }
    }

    public async Task<bool> ReloadAsync()
    {
        if (_busy)
            return false;
        if (IsDirty)
        {
            if (!await _context.Dialogs.ConfirmAsync(T("载入当前配置"),
                    T("当前有未保存修改，是否重新载入并丢弃这些修改？"),
                    T("载入并丢弃修改"), T("取消"), dangerous: true).ConfigureAwait(true))
                return false;
        }
        ReloadFromContext();
        SetStatus("已重新载入启动器规则配置。", RuntimeStatusSeverity.Success);
        return true;
    }

    public async Task RestoreDefaultsAsync()
    {
        if (_busy)
            return;
        var count = Math.Max(0, ServerSettingsCatalog.Supported.Count - 2);
        if (!await _context.Dialogs.ConfirmAsync(T("恢复默认"),
                F("将把 {0} 项恢复为启动器默认值，并保留未知/自定义行。继续？", count),
                T("恢复默认"), T("取消")).ConfigureAwait(true))
            return;
        var ticket = _draft.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey]);
        var round = _draft.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey]);
        var extra = _draft.ExtraLines.ToList();
        _draft = ServerSettingsProfile.CreateDefault();
        _draft.ExtraLines.Clear();
        _draft.ExtraLines.AddRange(extra);
        _draft.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], ticket);
        _draft.SetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey], round);
        RebuildRules();
        OnPropertyChanged(nameof(IsDirty));
        SetDirty(!string.Equals(Signature(_draft), _baselineSignature, StringComparison.Ordinal));
        SetStatus("已恢复默认值；尚未保存。", RuntimeStatusSeverity.Warning);
        RefreshRuntimeStatus();
    }

    public async Task<HostStartResult> StartHostAsync(HostSettings host, Action? beforeServer = null)
    {
        if (_busy)
            throw new InvalidOperationException("A server settings operation is already in progress.");
        _busy = true;
        RaiseCommandStates();
        try
        {
            var rules = BuildProfile();
            ApplyLauncherValues(host);
            HostSettingsRuleSync.PrepareForHost(host, rules);
            var result = await _context.Runtime.StartHostAsync(host, rules, beforeServer).ConfigureAwait(true);
            _draft = _context.ServerSettingsProfile.Clone();
            SetBaseline(_draft);
            RebuildRules();
            SetDirty(false);
            if (result.RulesConfirmed)
                SetStatus("运行时规则值已确认。客户端界面与对局效果需分别确认。", RuntimeStatusSeverity.Success);
            else
                SetStatus("开图命令已发送，服务器规则回读未确认。", RuntimeStatusSeverity.Warning);
            RefreshRuntimeStatus();
            return result;
        }
        finally
        {
            _busy = false;
            RaiseCommandStates();
        }
    }

    public async Task<bool> ConfirmCloseAsync()
    {
        if (!IsDirty)
            return true;
        var choice = await _context.Dialogs.ChooseAsync(T("服务器设置"),
            T("服务器规则有未保存的修改。是否保存后退出？选择“否”将丢弃修改。"),
            new[] { T("保存并退出"), T("丢弃修改并退出"), T("取消") }).ConfigureAwait(true);
        if (choice == 0)
            return await SaveAsync().ConfigureAwait(true);
        return choice == 1;
    }

    private void ReloadFromContext()
    {
        _draft = _context.ServerSettingsProfile.Clone();
        BindLauncherValues(_context.RoomProfile.ToHostSettings(_draft));
        SetBaseline(_draft);
        RebuildRules();
        SetDirty(false);
        RefreshRuntimeStatus();
    }

    private void RefreshCategories()
    {
        var selected = _selectedCategoryIndex;
        var categories = ServerSettingsCatalog.Groups
            .Select(info => new ServerCategoryChoice(
                info.Group,
                LauncherLocalization.T(info.Label),
                ServerSettingsCatalog.InGroup(info.Group).Count()))
            .ToList();
        _selectedCategoryIndex = Math.Clamp(selected, 0, Math.Max(0, categories.Count - 1));
        for (var index = 0; index < categories.Count; index++)
            categories[index].IsSelected = index == _selectedCategoryIndex;
        Categories = categories;
        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(SelectedCategoryIndex));
        OnPropertyChanged(nameof(IsRulesCategorySelected));
        OnPropertyChanged(nameof(IsOtherCategorySelected));
    }

    private void RebuildRules()
    {
        RebuildRuleSections();
        RefreshSelectedCategoryRules();
    }

    private void RefreshSelectedCategoryRules()
    {
        if (Categories.Count == 0)
        {
            Rules = Array.Empty<ServerRuleItem>();
            BooleanRules = Array.Empty<ServerRuleItem>();
            PercentRules = Array.Empty<ServerRuleItem>();
            return;
        }
        var group = SelectedGroup;
        var section = Sections.FirstOrDefault(item => item.Group == group);
        if (section is null)
        {
            Rules = Array.Empty<ServerRuleItem>();
            BooleanRules = Array.Empty<ServerRuleItem>();
            PercentRules = Array.Empty<ServerRuleItem>();
            return;
        }
        var visibleKeys = ServerSettingsCatalog.PanelInGroup(group, roomSetup: _compact)
            .Select(definition => definition.Key)
            .ToHashSet(StringComparer.Ordinal);
        var items = section.Rules
            .Where(item => visibleKeys.Contains(item.Definition.Key))
            .ToList();
        Rules = items;
        BooleanRules = items.Where(item => item.IsBoolean).ToList();
        PercentRules = items.Where(item => !item.IsBoolean).ToList();
    }

    private ServerRuleItem CreateRuleItem(ServerSettingDefinition definition) =>
        new(definition, _draft, _baselineProfile, OnRuleChanged);

    private void RebuildRuleSections()
    {
        var sections = new Dictionary<ServerSettingGroup, ServerRuleSection>();
        for (var index = 0; index < ServerSettingsCatalog.Groups.Count; index++)
        {
            var info = ServerSettingsCatalog.Groups[index];
            var items = ServerSettingsCatalog.InGroup(info.Group)
                .Select(CreateRuleItem)
                .ToList();
            sections[info.Group] = new ServerRuleSection(
                info.Group,
                (index + 1).ToString("00"),
                LauncherLocalization.T(info.Label),
                items);
        }

        RuleColumn1 = new ServerRuleColumn("01", sections[ServerSettingGroup.Weapons],
            sections[ServerSettingGroup.Classes]);
        RuleColumn2 = new ServerRuleColumn("02", sections[ServerSettingGroup.Other],
            sections[ServerSettingGroup.Vehicles]);
        RuleColumn3 = new ServerRuleColumn("03", sections[ServerSettingGroup.Gadgets],
            sections[ServerSettingGroup.Rules]);
        Sections = ServerSettingsCatalog.Groups
            .Select(info => sections[info.Group])
            .ToList();

        PendingRuleCount = RuleColumn1.First.Rules
            .Concat(RuleColumn1.Second.Rules)
            .Concat(RuleColumn2.First.Rules)
            .Concat(RuleColumn2.Second.Rules)
            .Concat(RuleColumn3.First.Rules)
            .Concat(RuleColumn3.Second.Rules)
            .Count(item => item.IsChanged);
        OnPropertyChanged(nameof(PendingRuleCount));
        OnPropertyChanged(nameof(HasPendingRuleChanges));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(TicketCountScale));
        OnPropertyChanged(nameof(TicketCountText));
        OnPropertyChanged(nameof(RoundTimeLimit));
        OnPropertyChanged(nameof(RoundTimeText));
    }

    private void UpdateRuleSummary()
    {
        var columns = new[] { RuleColumn1, RuleColumn2, RuleColumn3 };
        PendingRuleCount = columns
            .SelectMany(column => column.First.Rules.Concat(column.Second.Rules))
            .Count(item => item.IsChanged);
        OnPropertyChanged(nameof(PendingRuleCount));
        OnPropertyChanged(nameof(HasPendingRuleChanges));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(SummaryText));
    }

    private void OnRuleChanged(ServerRuleItem item)
    {
        var def = item.Definition;
        if (def.Kind == ServerSettingValueKind.Boolean)
            _draft.SetBoolean(def, item.BoolValue);
        else
            _draft.SetPercent(def, (int)Math.Round(item.PercentValue));
        if (def.Key == ServerSettingsCatalog.TicketCountScaleKey)
        {
            OnPropertyChanged(nameof(TicketCountScale));
            OnPropertyChanged(nameof(TicketCountText));
        }
        else if (def.Key == ServerSettingsCatalog.RoundTimeLimitKey)
        {
            OnPropertyChanged(nameof(RoundTimeLimit));
            OnPropertyChanged(nameof(RoundTimeText));
        }
        SetDirty(!string.Equals(Signature(_draft), _baselineSignature, StringComparison.Ordinal));
        RefreshRuntimeStatus();
        OnPropertyChanged(nameof(DirtyText));
        foreach (var section in new[] { RuleColumn1, RuleColumn2, RuleColumn3 }
                     .SelectMany(column => new[] { column.First, column.Second }))
            section.RefreshSummary();
        RuleColumn1.RefreshSummary();
        RuleColumn2.RefreshSummary();
        RuleColumn3.RefreshSummary();
        UpdateRuleSummary();
    }

    private ServerRuleItem? FindRule(string key) =>
        Sections.SelectMany(section => section.Rules)
            .FirstOrDefault(item => string.Equals(item.Definition.Key, key, StringComparison.Ordinal));

    private void SetDirty(bool dirty)
    {
        if (_isDirty == dirty)
            return;
        _isDirty = dirty;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasDirty));
        OnPropertyChanged(nameof(DirtyText));
    }

    private void MarkLauncherDirty()
    {
        SetDirty(true);
        OnPropertyChanged(nameof(DirtyText));
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    private void RaiseCommandStates()
    {
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        RestoreDefaultsCommand.RaiseCanExecuteChanged();
    }

    public void RefreshLanguage()
    {
        RefreshCategories();
        RebuildRules();
        OnPropertyChanged(nameof(SectionTitle));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(LoadLabel));
        OnPropertyChanged(nameof(DefaultsLabel));
        OnPropertyChanged(nameof(DirtyText));
        OnPropertyChanged(nameof(SaveHint));
        OnPropertyChanged(nameof(PathLabel));
        OnPropertyChanged(nameof(TicketCountLabel));
        OnPropertyChanged(nameof(RoundTimeLabel));
        OnPropertyChanged(nameof(RefreshRateLabel));
        OnPropertyChanged(nameof(FlagsLabel));
        OnPropertyChanged(nameof(DisablePreRoundLabel));
        OnPropertyChanged(nameof(SpectatorLabel));
        OnPropertyChanged(nameof(UseProxyLabel));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(SummaryText));
        RefreshRuntimeStatus();
    }

    private void SetBaseline(ServerSettingsProfile profile)
    {
        _baselineProfile = profile.Clone();
        _baselineSignature = Signature(profile);
    }

    private static string Signature(ServerSettingsProfile profile) =>
        profile.ToDocument().Format();

    private void HandleError(Exception ex)
    {
        _context.Log.Error("Server settings command failed: " + ex.Message);
        SetStatus("保存服务器规则失败。", RuntimeStatusSeverity.Error);
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _active = false;
        try { _runtimePollCts?.Cancel(); } catch { }
        _runtimePollCts?.Dispose();
        _runtimePollCts = null;
    }
}
