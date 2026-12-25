using System.Drawing;
using System.Globalization;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed class BotBehaviorPage : AppPage
{
    private static readonly string[] Scopes = { "all", "team1", "team2" };
    private static readonly string[] Groups = { "战略与协同", "战斗与生存", "支援与载具", "出生与命令" };
    private readonly BotBehaviorEditor _editor = new();
    private readonly Dictionary<string, UiSnapSlider> _sliders = new();
    private readonly Dictionary<string, Label> _titles = new();
    private readonly Dictionary<string, Label> _descriptions = new();
    private readonly Dictionary<string, UiTextBox> _seconds = new();
    private readonly Dictionary<string, LauncherCardPanel> _cards = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly ToolTip _tips = new();
    private readonly HudComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private readonly HudComboBox _group = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly UiTextBox _instance = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Label _pending = new() { AutoSize = true };
    private readonly FlowLayoutPanel _cardsPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true };
    private readonly Button _apply = UiFactory.MakeActionButton("确认并应用");
    private readonly Button _read = UiFactory.MakeSmallButton("读取局内当前值");
    private readonly Button _defaults = UiFactory.MakeSmallButton("恢复默认");
    private readonly Button _browse = UiFactory.MakeSmallButton("选择目录");
    private TableLayoutPanel _root = null!;
    private CancellationTokenSource? _operation;
    private bool _cancelOperationWhenHostingEnds;
    private bool _automaticReadAttempted;
    private object? _hostSession;
    private bool _binding;
    private bool _disposed;
    private int _resizedAvailable = int.MinValue;
    private float _resizedScale = -1f;
    private string _statusSource = "尚未读取局内值。进入房主对局后自动读取，修改后点击确认应用。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private string Scope => Scopes[Math.Max(0, _scope.SelectedIndex)];
    private BotBehaviorDraft Current => _editor.Get(Scope);
    private bool Hosting => Host.IsFeatureUiShown && Host.IsRconAuthenticated &&
        (Host.RoomSession.Current is not null || Host.LanSession.Current is not null);
    private object? CurrentSession => (object?)Host.RoomSession.Current ?? Host.LanSession.Current;

    public BotBehaviorPage(ILauncherHost host) : base(PageIds.BotBehavior, "Bot 行为", host)
    {
        BuildUi();
        _instance.Text = Host.Settings.BotServerInstancePath;
        if (string.IsNullOrWhiteSpace(_instance.Text) && File.Exists(Host.Settings.BfvPath))
            _instance.Text = Path.GetDirectoryName(Host.Settings.BfvPath) ?? "";
        _scope.SelectedIndexChanged += (_, _) => { if (!_binding) BindDraft(); };
        _group.SelectedIndexChanged += (_, _) => ShowGroup();
        _instance.TextChanged += (_, _) => { if (!_binding) InvalidateSnapshot(); };
        _apply.Click += async (_, _) => await ApplyAsync();
        _read.Click += async (_, _) => await ReadAsync();
        _defaults.Click += (_, _) => RestoreDefaults();
        _browse.Click += (_, _) => Browse();
        _cardsPanel.SizeChanged += (_, _) => ResizeCards();
        _timer.Tick += async (_, _) =>
        {
            if (!Hosting && _operation is not null && _cancelOperationWhenHostingEnds)
                _operation.Cancel();
            UpdateAvailability();
            await ReadOnActivationAsync();
        };
        RefreshLanguage();
        BindDraft();
    }

    private void BuildUi()
    {
        _root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
            BackColor = Color.Transparent, Padding = new Padding(12), Margin = new Padding(0) };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 7; i++)
            _root.RowStyles.Add(new RowStyle(i == 4 ? SizeType.Percent : SizeType.AutoSize, i == 4 ? 100 : 0));
        _root.Controls.Add(new Label { Text = "Bot 行为", Font = UiTheme.PageTitleFont,
            ForeColor = UiTheme.TextPrimary, AutoSize = true, Margin = new Padding(0, 0, 0, 6) }, 0, 0);
        _root.Controls.Add(new Label { Text = "20 项行为控制 · 重启启动器恢复默认 · 确认后由游戏插件回报结果",
            ForeColor = UiTheme.TextMuted, AutoSize = true, Margin = new Padding(0, 0, 0, 8) }, 0, 1);

        var setup = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4,
            BackColor = Color.Transparent, Margin = new Padding(0) };
        setup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        setup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        setup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        setup.Controls.Add(new Label { Text = "服务器实例目录", AutoSize = true, Anchor = AnchorStyles.Left,
            ForeColor = UiTheme.TextSecondary }, 0, 0);
        UiTheme.CenterRowControl(_instance, stretchWidth: true);
        setup.Controls.Add(_instance, 1, 0);
        setup.Controls.Add(_browse, 2, 0);
        setup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _root.Controls.Add(setup, 0, 2);
        _tips.SetToolTip(_instance, Loc.T("选择 bfv.exe 所在目录；使用独立服务器实例时，选择该实例目录。插件位于此目录的 plugins 文件夹内。"));

        var selectors = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
            BackColor = Color.Transparent, WrapContents = true, Margin = new Padding(0, 8, 0, 8) };
        selectors.Controls.Add(new Label { Text = "调整范围", AutoSize = true, ForeColor = UiTheme.TextSecondary });
        selectors.Controls.Add(_scope);
        selectors.Controls.Add(new Label { Text = "行为分类", AutoSize = true, ForeColor = UiTheme.TextSecondary });
        selectors.Controls.Add(_group);
        selectors.Controls.Add(_pending);
        UiTheme.CenterFlowChildren(selectors);
        _root.Controls.Add(selectors, 0, 3);
        _cardsPanel.BackColor = Color.Transparent;
        _root.Controls.Add(_cardsPanel, 0, 4);

        foreach (var definition in BotBehaviorCatalog.All)
        {
            var d = definition;
            var card = new LauncherCardPanel { CardColor = UiTheme.CardFillSoft, BorderColor = UiTheme.CardBorder,
                Padding = new Padding(12, 10, 12, 6), Margin = new Padding(0, 0, 10, 10), Width = 400, Height = 174 };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                BackColor = Color.Transparent, Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            var titleRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true,
                BackColor = Color.Transparent, Margin = new Padding(0) };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var title = new Label { AutoSize = true, Font = UiTheme.SectionFont, ForeColor = UiTheme.TextPrimary };
            _titles.Add(d.Key, title);
            titleRow.Controls.Add(title, 0, 0);
            if (d.IsSeconds)
            {
                var seconds = new UiTextBox { Width = 90, Text = d.DefaultValue };
                _seconds.Add(d.Key, seconds);
                _tips.SetToolTip(seconds, Loc.T("可输入精确秒数，允许超出滑块范围。"));
                seconds.TextChanged += (_, _) =>
                {
                    if (_binding) return;
                    Current.Values[d.Key] = seconds.Text.Trim();
                    Current.Changed.Add(d.Key);
                    if (d.IsValid(Current.Values[d.Key]))
                    {
                        _binding = true;
                        _sliders[d.Key].ValueTextOverride = d.Display(Current.Values[d.Key]);
                        _sliders[d.Key].Value = d.ToPosition(Current.Values[d.Key]);
                        _sliders[d.Key].RefreshValueText();
                        _binding = false;
                    }
                    if (!d.IsValid(Current.Values[d.Key]))
                    {
                        _sliders[d.Key].ValueTextOverride = "—";
                        _sliders[d.Key].RefreshValueText();
                    }
                    UpdateAvailability();
                };
                titleRow.Controls.Add(seconds, 1, 0);
            }
            layout.Controls.Add(titleRow, 0, 0);
            var description = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = UiTheme.TextMuted,
                Margin = new Padding(0, 5, 0, 0), BackColor = Color.Transparent };
            _descriptions.Add(d.Key, description);
            layout.Controls.Add(description, 0, 1);
            var slider = new UiSnapSlider(0, 100, d.Step, "", formatter: p => d.Display(d.FromPosition(p)))
                { Value = 50, AccessibleName = d.Title };
            // Endpoints use the mapping. The live value label is refreshed separately below.
            _sliders.Add(d.Key, slider);
            slider.ValueChanged += (_, _) =>
            {
                if (_binding) return;
                Current.Values[d.Key] = d.FromPosition(slider.Value);
                Current.Changed.Add(d.Key);
                _binding = true;
                if (_seconds.TryGetValue(d.Key, out var field)) field.Text = Current.Values[d.Key];
                _binding = false;
                slider.ValueTextOverride = d.Display(Current.Values[d.Key]);
                slider.RefreshValueText();
                UpdateAvailability();
            };
            layout.Controls.Add(slider, 0, 2);
            card.Controls.Add(layout);
            _cards.Add(d.Key, card);
            _cardsPanel.Controls.Add(card);
        }

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
            BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 4) };
        actions.Controls.AddRange(new Control[] { _apply, _read, _defaults });
        UiTheme.CenterFlowChildren(actions);
        _root.Controls.Add(actions, 0, 5);
        _status.ForeColor = UiTheme.TextMuted;
        _status.Margin = new Padding(0, 4, 0, 0);
        _root.Controls.Add(_status, 0, 6);
        View.Controls.Add(_root);
    }

    private void BindDraft()
    {
        _binding = true;
        foreach (var d in BotBehaviorCatalog.All)
        {
            var value = Current.Values[d.Key];
            if (d.IsValid(value)) _sliders[d.Key].Value = d.ToPosition(value);
            _sliders[d.Key].ValueTextOverride = d.IsValid(value) ? d.Display(value) : "—";
            if (_seconds.TryGetValue(d.Key, out var field)) field.Text = value;
            _sliders[d.Key].RefreshValueText();
        }
        _binding = false;
        RefreshTitles();
        UpdateAvailability();
    }

    private void RestoreDefaults()
    {
        foreach (var d in BotBehaviorCatalog.All)
        {
            Current.Values[d.Key] = d.DefaultValue;
            Current.Changed.Add(d.Key);
        }
        BindDraft();
        SetStatus("当前范围的 20 项参数已恢复默认草稿。点击确认后在局内应用。");
    }

    private async Task ApplyAsync()
    {
        if (!Hosting || Current.Changed.Count == 0) return;
        var scope = Scope;
        var draft = Current;
        var session = CurrentSession;
        var values = draft.Changed.ToDictionary(x => x, x => draft.Values[x]);
        if (values.Any(x => !BotBehaviorCatalog.Get(x.Key).IsValid(x.Value)))
        {
            SetStatus("秒数输入无效，请输入大于或等于 0 的有限数字。", UiTheme.Warning);
            return;
        }
        await RunAsync(async token =>
        {
            var snapshot = await new BotBehaviorBridge(_instance.Text.Trim()).ApplyAsync(scope, values, token);
            CheckConfirmation(token, session);
            _editor.Reconcile(snapshot, scope);
            SetStatus("游戏插件已确认应用。后续行为决策使用新参数，既有动作会在下一次决策时调整。", UiTheme.Success);
            BindDraft();
        });
    }

    private async Task ReadAsync()
    {
        if (!Hosting) return;
        if (Current.Changed.Count > 0 && UiMessageBox.Show(View,
            Loc.T("读取局内值会替换当前范围尚未应用的草稿。继续？"), Loc.T("读取 Bot 行为"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var scope = Scope;
        var session = CurrentSession;
        await RunAsync(async token =>
        {
            var snapshot = await new BotBehaviorBridge(_instance.Text.Trim()).ReadAsync(token);
            CheckConfirmation(token, session);
            _editor.Reconcile(snapshot, scope);
            BindDraft();
            SetStatus("已读取局内当前值。“双方”显示全局值，标记的项目表示至少一队另有覆盖。", UiTheme.Success);
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_operation is not null || !Hosting || string.IsNullOrWhiteSpace(_instance.Text)) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Host.Lifetime);
        _operation = cancellation;
        _cancelOperationWhenHostingEnds = true;
        _root.Enabled = false;
        SetStatus("正在等待游戏插件确认，请保持对局运行。");
        try
        {
            SaveToSettings();
            Host.PrepareBotBehaviorSession(_instance.Text.Trim());
            await action(cancellation.Token);
        }
        catch (OperationCanceledException) { SetStatus("操作已取消，结果尚未确认。重新进入房主对局后读取当前值。", UiTheme.Warning); }
        catch (TimeoutException)
        {
            SetStatus("未收到游戏插件确认，结果尚未确认。请检查实例目录、插件是否已加载，并在对局运行时读取当前值。", UiTheme.Warning);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Bot behavior operation failed: " + ex.Message);
            SetStatus("Bot 行为操作失败。草稿已保留，请检查目录和插件后重试。", UiTheme.Error);
        }
        finally
        {
            _cancelOperationWhenHostingEnds = false;
            _operation = null;
            if (!_disposed) { _root.Enabled = true; UpdateAvailability(); }
        }
    }

    private void Browse()
    {
        using var dialog = new FolderBrowserDialog { Description = Loc.T("选择 BFV 游戏目录或服务器实例目录"),
            UseDescriptionForTitle = true, SelectedPath = _instance.Text };
        if (dialog.ShowDialog(View) == DialogResult.OK) _instance.Text = dialog.SelectedPath;
    }

    private void SetStatus(string source, Color? color = null, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        if (_disposed) return;
        _status.Text = args.Length == 0 ? Loc.T(source) : Loc.F(source, args);
        _status.ForeColor = color ?? UiTheme.TextMuted;
    }

    private void RefreshTitles()
    {
        foreach (var d in BotBehaviorCatalog.All)
        {
            _titles[d.Key].Text = Scope == "all" && _editor.Snapshot?.HasDifferentTeams(d.Key) == true
                ? Loc.F("{0}（分队覆盖）", Loc.T(d.Title)) : Loc.T(d.Title);
            _descriptions[d.Key].Text = Loc.T(d.Description);
            _sliders[d.Key].AccessibleName = Loc.T(d.Title);
        }
    }

    private void ShowGroup()
    {
        var group = Groups[Math.Max(0, _group.SelectedIndex)];
        foreach (var d in BotBehaviorCatalog.All) _cards[d.Key].Visible = d.Group == group;
        _cardsPanel.AutoScrollPosition = Point.Empty;
        ResizeCards();
    }

    private void ResizeCards()
    {
        var scale = Math.Max(1f, View.DeviceDpi / 96f);
        var available = _cardsPanel.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - (int)(12 * scale);
        if (available == _resizedAvailable && Math.Abs(scale - _resizedScale) < 0.001f)
            return;

        _resizedAvailable = available;
        _resizedScale = scale;
        var columns = available >= 760 * scale ? 2 : 1;
        foreach (var card in _cards.Values)
        {
            card.Width = Math.Max((int)(300 * scale), available / columns - card.Margin.Horizontal);
            card.Height = (int)(160 * scale);
        }
    }

    private void UpdateAvailability()
    {
        if (_disposed) return;
        var valid = Current.Changed.All(x => BotBehaviorCatalog.Get(x).IsValid(Current.Values[x]));
        _apply.Enabled = Hosting && _operation is null && Current.Changed.Count > 0 && valid &&
            !string.IsNullOrWhiteSpace(_instance.Text);
        _read.Enabled = Hosting && _operation is null && !string.IsNullOrWhiteSpace(_instance.Text);
        _pending.Text = Loc.F("当前范围有 {0} 项待应用", Current.Changed.Count);
        _pending.ForeColor = Current.Changed.Count > 0 ? UiTheme.Warning : UiTheme.TextMuted;
    }

    public override void RefreshLanguage()
    {
        _binding = true;
        var scope = Math.Max(0, _scope.SelectedIndex);
        var group = Math.Max(0, _group.SelectedIndex);
        _scope.Items.Clear();
        _scope.Items.AddRange(Scopes.Select(x => (object)Loc.T(BotBehaviorCatalog.ScopeTitle(x))).ToArray());
        _scope.SelectedIndex = scope;
        _group.Items.Clear();
        _group.Items.AddRange(Groups.Select(x => (object)Loc.T(x)).ToArray());
        _group.SelectedIndex = group;
        _binding = false;
        _tips.SetToolTip(_instance, Loc.T("选择 bfv.exe 所在目录；使用独立服务器实例时，选择该实例目录。插件位于此目录的 plugins 文件夹内。"));
        foreach (var field in _seconds.Values) _tips.SetToolTip(field, Loc.T("可输入精确秒数，允许超出滑块范围。"));
        RefreshTitles();
        foreach (var d in BotBehaviorCatalog.All)
        {
            var slider = _sliders[d.Key];
            var value = Current.Values[d.Key];
            slider.ValueTextOverride = d.IsValid(value) ? d.Display(value) : "—";
            slider.RefreshValueText();
        }
        _status.Text = _statusArgs.Length == 0 ? Loc.T(_statusSource) : Loc.F(_statusSource, _statusArgs);
        ShowGroup();
        UpdateAvailability();
    }

    public override void SaveToSettings() => Host.Settings.BotServerInstancePath = _instance.Text.Trim();
    public override void OnActivated() { _timer.Start(); UpdateAvailability(); ResizeCards(); _ = ReadOnActivationAsync(); }
    public override void OnDeactivated() => _timer.Stop();
    public override void OnDpiChanged() => ResizeCards();
    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            _operation?.Cancel();
            _timer.Stop();
            InvalidateSnapshot();
        }
        UpdateAvailability();
    }

    private void InvalidateSnapshot()
    {
        _editor.Invalidate();
        _automaticReadAttempted = false;
        SetStatus("尚未读取局内值。进入房主对局后自动读取，修改后点击确认应用。");
        RefreshTitles();
    }

    private async Task ReadOnActivationAsync()
    {
        var session = CurrentSession;
        if (!ReferenceEquals(_hostSession, session))
        {
            _hostSession = session;
            InvalidateSnapshot();
        }
        if (_disposed || !Hosting || _operation is not null || _automaticReadAttempted || string.IsNullOrWhiteSpace(_instance.Text)) return;
        _automaticReadAttempted = true;
        await RunAsync(async token =>
        {
            var snapshot = await new BotBehaviorBridge(_instance.Text.Trim()).ReadAsync(token);
            CheckConfirmation(token, session);
            _editor.Reconcile(snapshot);
            BindDraft();
            SetStatus("已同步局内当前值，尚未应用的分队草稿已保留。", UiTheme.Success);
        });
    }

    private void CheckConfirmation(CancellationToken token, object? session)
    {
        token.ThrowIfCancellationRequested();
        if (!Hosting || !ReferenceEquals(session, CurrentSession)) throw new OperationCanceledException(token);
    }

    public override bool ConfirmClose() => !_editor.Drafts.Any(x => x.Changed.Count > 0) ||
        UiMessageBox.Show(View, Loc.T("Bot 行为有尚未应用的修改。仍要退出？"), Loc.T("未应用的修改"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

    public override void Dispose()
    {
        _disposed = true;
        _operation?.Cancel();
        _timer.Dispose();
        _tips.Dispose();
        base.Dispose();
    }
}
