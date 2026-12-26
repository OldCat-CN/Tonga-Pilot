using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// LAN room discovery/join. It does not reference LAN host or online pages;
/// all shared operations go through ILauncherHost.
/// </summary>
internal sealed class LanBrowsePage : AppPage
{
    private static readonly string[] LanColumnHeaderSources =
    {
        "房间", "地图 / 模式", "状态", "玩家", "延迟"
    };
    private const int LanSubItemCount = 5;
    private const string AdapterLoadingCaptionSource = "正在读取局域网网卡...";
    private const string DiscoveryLoadingCaptionSource = "正在发现局域网房间...";
    private static readonly TimeSpan DiscoveryLoadingGrace = TimeSpan.FromSeconds(1.5);

    private ComboBox _adapterCombo = null!;
    private Button _refreshButton = null!;
    private Button _listenButton = null!;
    private UiTextBox _manualBox = null!;
    private Button _manualButton = null!;
    private HudRichListView _list = null!;
    private Button _joinButton = null!;
    private Button _copyCodeButton = null!;
    private Label _statusLabel = null!;
    private HudLoadingView _loadingView = null!;
    private RoomListPager _pager = null!;
    private IReadOnlyList<LanDiscoveredRoom> _lastRooms = Array.Empty<LanDiscoveredRoom>();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private LanDirectoryBrowser? _browser;
    private bool _updatingAdapters;
    private bool _adaptersLoaded;
    private bool _adapterLoading;
    private int _adapterLoadVersion;
    private string _loadingCaptionSource = AdapterLoadingCaptionSource;
    private DateTime? _discoveryLoadingStartedUtc;
    private string _statusSource = "选择网卡开始发现。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private string _lastSignature = string.Empty;
    private long _lastBrowserRevision = long.MinValue;
    private readonly List<int> _changedLanRowIndexes = new();
    private readonly Dictionary<string, ListViewItem> _rowsByKey = new(StringComparer.Ordinal);

    public LanBrowsePage(ILauncherHost host)
        : base(PageIds.LanList, "局域网房间列表", host)
    {
        BuildUi();
        _timer.Tick += (_, _) => UpdateDiscoveryList();
        View.HandleCreated += (_, _) => ApplyLanListLayout();
        _list.HandleCreated += (_, _) => ApplyLanListLayout();
        _list.ClientSizeChanged += (_, _) => ApplyLanListLayout();
        ApplyLanListLayout();
    }

    public override void OnDpiChanged() => ApplyLanListLayout();

    public override void BindFromSettings() => SyncPageSizeFromSettings();

    public override void OnActivated()
    {
        if (!Host.IsFeatureUiShown)
            return;

        SyncPageSizeFromSettings();
        _pager?.RefreshDpiMetrics();

        if (!_adaptersLoaded)
        {
            ShowLoadingView(AdapterLoadingCaptionSource);
            if (!_adapterLoading)
                _ = ReloadAdaptersAsync(startDiscoveryWhenDone: true);
            return;
        }

        if (_browser is null)
            StartDiscovery();
    }

    public override void OnDeactivated()
    {
        HideLoadingView();
        if (_browser is not null)
            StopDiscovery("局域网发现已停止。");
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            HideLoadingView();
            StopDiscovery(null);
        }
    }

    public override void RefreshLanguage()
    {
        RefreshStatusText();
        UpdateColumnHeaders();
        UpdateListenButtonText();
        _pager?.RefreshLanguage();
        if (_loadingView is not null && !_loadingView.IsDisposed)
            _loadingView.Caption = Loc.T(_loadingCaptionSource);
        _adapterCombo?.Invalidate();
        if (_list is not null)
        {
            foreach (ListViewItem item in _list.Items)
            {
                if (item.Tag is LanRowItem row)
                    row.Signature = string.Empty;
            }
            _list.Invalidate();
        }
        _lastBrowserRevision = long.MinValue;
        if (_browser is not null)
            UpdateDiscoveryList();
    }

    public override void Dispose()
    {
        _adapterLoadVersion++;
        _loadingView?.Stop();
        _timer.Stop();
        _timer.Dispose();
        StopDiscovery(null);
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 8)
        };
        heading.Controls.Add(new Label
        {
            Text = "局域网房间列表",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 0, 0, 4)
        }, 0, 0);
        heading.Controls.Add(new Label
        {
            Text = "选择与房主同一子网的网卡来发现房间。加入房间需要双方使用相同版本的 Tonga-Pilot 和支持 LAN 运行时模式的 Tonga.dll。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(0, 0, 0, 0)
        }, 0, 1);
        layout.Controls.Add(heading, 0, 0);

        var adapterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 2)
        };
        adapterFlow.Controls.Add(new Label
        {
            Text = "局域网网卡",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 8, 8, 0)
        });
        _adapterCombo = new HudComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 340,
            Margin = new Padding(0, 3, 6, 3)
        };
        _adapterCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingAdapters && _browser is not null)
                StartDiscovery();
            else
                UpdateButtons();
        };
        _refreshButton = UiFactory.MakeSmallButton("刷新网卡");
        _refreshButton.Click += async (_, _) =>
        {
            if (_adapterLoading)
                return;
            var wasRunning = _browser is not null;
            await ReloadAdaptersAsync(startDiscoveryWhenDone: wasRunning);
        };
        _listenButton = UiFactory.MakeSmallButton("开始发现");
        _listenButton.Click += (_, _) =>
        {
            if (_browser is null)
                StartDiscovery();
            else
                StopDiscovery("局域网发现已停止。");
        };
        adapterFlow.Controls.Add(_adapterCombo);
        adapterFlow.Controls.Add(_refreshButton);
        adapterFlow.Controls.Add(_listenButton);
        UiTheme.CenterFlowChildren(adapterFlow);
        layout.Controls.Add(adapterFlow, 0, 1);

        var manualFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 6)
        };
        manualFlow.Controls.Add(new Label
        {
            Text = "手动查询",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 8, 8, 0)
        });
        _manualBox = new UiTextBox
        {
            Width = 360,
            HintText = "IP 或 LL1/IP/登记ID",
            Margin = new Padding(0, 3, 6, 3)
        };
        _manualBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                StartManualLookup();
            }
        };
        _manualButton = UiFactory.MakeSmallButton("查询");
        _manualButton.Click += (_, _) => StartManualLookup();
        manualFlow.Controls.Add(_manualBox);
        manualFlow.Controls.Add(_manualButton);
        UiTheme.CenterFlowChildren(manualFlow);
        layout.Controls.Add(manualFlow, 0, 2);

        var listHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        listHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _list = new HudRichListView
        {
            Dock = DockStyle.Fill,
            View = System.Windows.Forms.View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            UseCompatibleStateImageBehavior = false,
            BorderStyle = BorderStyle.FixedSingle
        };
        for (var i = 0; i < LanColumnHeaderSources.Length; i++)
        {
            _list.Columns.Add(
                Loc.T(LanColumnHeaderSources[i]),
                120,
                HorizontalAlignment.Left);
        }
        _list.PaintItem = e => ServerListPainter.PaintItem(e, PresentationOf(e.Item));
        _list.PaintSubItem = e => ServerListPainter.PaintSubItem(e, PresentationOf(e.Item));
        _list.SelectedIndexChanged += (_, _) => UpdateJoinButton();
        _list.DoubleClick += async (_, _) => await JoinSelectedLanRoomAsync();

        _loadingView = new HudLoadingView
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Visible = false
        };
        listHost.Controls.Add(_list, 0, 0);
        listHost.Controls.Add(_loadingView, 0, 0);
        layout.Controls.Add(listHost, 0, 3);

        _pager = new RoomListPager
        {
            Margin = new Padding(0, 0, 0, 6)
        };
        _pager.PageChanged += (_, _) => RefreshLanRoomPage(revealSelection: true);
        _pager.PageSizeChanged += (_, _) =>
        {
            Host.Settings.RoomListPageSize = _pager.PageSize;
            _pager.SetState(0, _lastRooms.Count);
            RefreshLanRoomPage(revealSelection: true);
        };
        _pager.SetPageSize(LauncherSettings.NormalizeRoomListPageSize(Host.Settings.RoomListPageSize));

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 0, 0)
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent
        };
        _joinButton = UiFactory.MakeSmallButton("加入房间");
        _joinButton.Click += async (_, _) => await JoinSelectedLanRoomAsync();
        _copyCodeButton = UiFactory.MakeSmallButton("复制查房码");
        _copyCodeButton.Click += (_, _) => CopySelectedShareCode();
        buttons.Controls.Add(_joinButton);
        buttons.Controls.Add(_copyCodeButton);
        bottom.Controls.Add(_pager, 0, 0);
        bottom.Controls.Add(buttons, 0, 1);

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(0, 4, 0, 0),
            Text = "选择网卡开始发现。"
        };
        bottom.Controls.Add(_statusLabel, 0, 2);
        layout.Controls.Add(bottom, 0, 4);

        View.Controls.Add(layout);
        SetStatus("选择网卡开始发现。");
        UpdateJoinButton();
        UpdateListenButtonText();
        UpdateButtons();
    }

    private void ShowLoadingView(string captionSource)
    {
        if (_loadingView is null || _loadingView.IsDisposed)
            return;
        _loadingCaptionSource = captionSource;
        _loadingView.Caption = Loc.T(captionSource);
        _loadingView.SetActive(true);
        _loadingView.Visible = true;
        _loadingView.BringToFront();
        if (_list.Visible)
            _list.Visible = false;
    }

    private void HideLoadingView()
    {
        if (_loadingView is null || _loadingView.IsDisposed)
            return;
        _loadingView.SetActive(false);
        if (_loadingView.Visible)
            _loadingView.Visible = false;
        if (_list is not null && !_list.IsDisposed && !_list.Visible)
            _list.Visible = true;
    }

    private void ApplyLanListLayout()
    {
        if (_list is null || _list.IsDisposed)
            return;
        ServerListPainter.ApplyListLayout(_list);
    }

    private static ServerRowPresentation? PresentationOf(ListViewItem? item)
        => (item?.Tag as LanRowItem)?.Presentation;

    private sealed class LanRowItem
    {
        public LanRowItem(LanRoom room, ServerRowPresentation presentation, string signature)
        {
            Room = room;
            Presentation = presentation;
            Signature = signature;
        }

        public LanRoom Room { get; set; }
        public ServerRowPresentation Presentation { get; set; }
        public string Signature { get; set; }
    }

    private async Task ReloadAdaptersAsync(bool startDiscoveryWhenDone)
    {
        if (_adapterCombo is null || _adapterLoading)
            return;

        _adapterLoading = true;
        var version = ++_adapterLoadVersion;
        var previous = (_adapterCombo.SelectedItem as LanAdapterItem)?.Adapter;
        var wasRunning = _browser is not null;
        UpdateButtons();

        IReadOnlyList<LanNetworkAdapter> discovered;
        try
        {
            // NetworkInterface enumeration can block on some adapters. Run it
            // off the UI thread so the page's loading animation keeps moving.
            discovered = await Task.Run(LanNetworkAdapter.Discover);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not enumerate LAN adapters: " + ex.Message);
            discovered = Array.Empty<LanNetworkAdapter>();
        }

        if (version != _adapterLoadVersion)
            return;
        _adapterLoading = false;
        if (View.IsDisposed)
            return;

        _updatingAdapters = true;
        try
        {
            _adapterCombo.BeginUpdate();
            try
            {
                _adapterCombo.Items.Clear();
                foreach (var adapter in discovered)
                    _adapterCombo.Items.Add(new LanAdapterItem(adapter));

                if (previous is not null)
                {
                    for (var i = 0; i < _adapterCombo.Items.Count; i++)
                    {
                        if (_adapterCombo.Items[i] is LanAdapterItem item &&
                            item.Adapter.Address.Equals(previous.Address) &&
                            item.Adapter.InterfaceIndex == previous.InterfaceIndex)
                        {
                            _adapterCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }

                if (_adapterCombo.SelectedIndex < 0 &&
                    _adapterCombo.Items.Count > 0)
                {
                    _adapterCombo.SelectedIndex = 0;
                }
            }
            finally
            {
                _adapterCombo.EndUpdate();
            }
        }
        finally
        {
            _updatingAdapters = false;
        }

        _adaptersLoaded = true;
        if (_adapterCombo.Items.Count == 0)
            SetStatus("未找到可用的私有 IPv4 网卡。");
        HideLoadingView();
        UpdateButtons();
        UpdateListenButtonText();

        var shouldStart = View.Visible && Host.IsFeatureUiShown &&
                          (wasRunning || startDiscoveryWhenDone) &&
                          _adapterCombo.SelectedItem is LanAdapterItem;
        if (shouldStart)
            StartDiscovery();
    }

    private void StartDiscovery()
    {
        if (_adapterCombo?.SelectedItem is not LanAdapterItem item)
        {
            SetStatus("未找到可用的私有 IPv4 网卡。");
            return;
        }

        StopDiscovery(null);
        try
        {
            var browser = new LanDirectoryBrowser(item.Adapter);
            browser.Start();
            _browser = browser;
            ClearRoomRows();
            _timer.Start();
            SetStatus("正在发现局域网房间...");
            BeginDiscoveryLoading();
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not start LAN discovery: " + ex.Message);
            SetStatus("无法启动局域网发现：{0}", ex.Message);
        }

        UpdateListenButtonText();
        UpdateButtons();
    }

    private void StartManualLookup()
    {
        if (_adapterCombo?.SelectedItem is not LanAdapterItem item)
        {
            SetStatus("未找到可用的私有 IPv4 网卡。");
            return;
        }

        var text = _manualBox.Text.Trim();
        if (!LanWire.TryParseLookup(item.Adapter, text, out var lookup) || lookup is null)
        {
            UiMessageBox.Show(View,
                Loc.T("请输入与所选网卡同子网的主机 IP，或完整的查房码。"),
                Loc.T("局域网查询"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        StopDiscovery(null);
        try
        {
            var browser = new LanDirectoryBrowser(item.Adapter, lookup.Host, lookup.RoomId);
            browser.Start();
            _browser = browser;
            ClearRoomRows();
            _timer.Start();
            SetStatus("正在定向查询 {0}...", lookup.Pinned
                ? LanWire.FormatShareCode(lookup.Host, lookup.RoomId!)
                : lookup.Host.ToString());
            BeginDiscoveryLoading();
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not start LAN lookup: " + ex.Message);
            SetStatus("无法启动局域网查询：{0}", ex.Message);
        }

        UpdateListenButtonText();
        UpdateButtons();
    }

    private void BeginDiscoveryLoading()
    {
        _discoveryLoadingStartedUtc = DateTime.UtcNow;
        if (View.Visible)
            ShowLoadingView(DiscoveryLoadingCaptionSource);
    }

    private void StopDiscovery(string? statusSource = null)
    {
        _discoveryLoadingStartedUtc = null;
        HideLoadingView();
        _timer.Stop();
        var browser = _browser;
        _browser = null;
        if (browser is not null)
        {
            try { browser.Dispose(); } catch { }
        }

        ClearRoomRows();
        if (statusSource is not null)
            SetStatus(statusSource);
        UpdateListenButtonText();
        UpdateButtons();
    }

    private void SyncPageSizeFromSettings()
    {
        var size = LauncherSettings.NormalizeRoomListPageSize(Host.Settings.RoomListPageSize);
        if (_pager.PageSize == size)
            return;
        _pager.SetPageSize(size);
        _pager.SetState(0, _lastRooms.Count);
        if (_lastRooms.Count > 0)
            RefreshLanRoomPage(revealSelection: false);
    }

    private void ClearRoomRows()
    {
        _lastSignature = string.Empty;
        _lastBrowserRevision = long.MinValue;
        _lastRooms = Array.Empty<LanDiscoveredRoom>();
        _rowsByKey.Clear();
        _changedLanRowIndexes.Clear();
        _pager?.SetState(0, 0);
        if (_list is not null && !_list.IsDisposed)
            _list.Items.Clear();
    }

    private void UpdateDiscoveryList()
    {
        var browser = _browser;
        if (browser is null || _list.IsDisposed)
        {
            _timer.Stop();
            return;
        }

        var revision = browser.Revision;
        var revisionChanged = revision != _lastBrowserRevision;
        if (revisionChanged)
        {
            _lastBrowserRevision = revision;
            _lastRooms = browser.GetRooms();
        }

        if (_discoveryLoadingStartedUtc is { } loadingStarted &&
            (_lastRooms.Count > 0 || DateTime.UtcNow - loadingStarted >= DiscoveryLoadingGrace))
        {
            _discoveryLoadingStartedUtc = null;
            HideLoadingView();
        }

        if (revisionChanged)
            RefreshLanRoomPage(revealSelection: false);

        if (!string.IsNullOrEmpty(browser.LastError))
            SetStatus("局域网发现失败：{0}", browser.LastError);
    }

    private bool RefreshLanRoomPage(bool revealSelection)
    {
        _pager.SetState(_pager.PageIndex, _lastRooms.Count);
        var pageStart = _pager.PageIndex * _pager.PageSize;
        var pageCount = Math.Min(_pager.PageSize, Math.Max(0, _lastRooms.Count - pageStart));
        var pageRooms = new List<LanDiscoveredRoom>(pageCount);
        for (var i = 0; i < pageCount; i++)
            pageRooms.Add(_lastRooms[pageStart + i]);

        var selectedKey = SelectedRoomKey();
        var signature = BuildRoomStructureSignature(pageRooms);
        var structureChanged = !string.Equals(signature, _lastSignature, StringComparison.Ordinal);
        if (structureChanged)
        {
            _lastSignature = signature;
            RebuildRoomRows(pageRooms, selectedKey);
            _list.Invalidate();
        }
        else
        {
            _changedLanRowIndexes.Clear();
            UpdateRoomRows(pageRooms, _changedLanRowIndexes);
            foreach (var index in _changedLanRowIndexes)
            {
                if (index >= 0 && index < _list.Items.Count)
                    _list.Invalidate(_list.Items[index].Bounds);
            }
        }

        if (structureChanged)
        {
            UpdateJoinButton();
            if (revealSelection && _list.SelectedItems.Count > 0)
                _list.SelectedItems[0].EnsureVisible();
        }

        return structureChanged;
    }

    private static string BuildRoomStructureSignature(IReadOnlyList<LanDiscoveredRoom> rooms)
    {
        // Only the row set and order determine the structure. Map/mode/player
        // metadata and the last-confirm time are updated in place without
        // rebuilding rows.
        return string.Join("\n", rooms.Select(item => RoomKey(item.Room)));
    }

    private void RebuildRoomRows(
        IReadOnlyList<LanDiscoveredRoom> rooms,
        string? selectedKey)
    {
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            _rowsByKey.Clear();
            foreach (var item in rooms)
            {
                var room = item.Room;
                var key = RoomKey(room);
                var listItem = CreateLanItem(item);
                _list.Items.Add(listItem);
                _rowsByKey[key] = listItem;
                if (selectedKey is not null && selectedKey == key)
                    listItem.Selected = true;
            }
        }
        finally
        {
            _list.EndUpdate();
        }
    }

    private ListViewItem CreateLanItem(LanDiscoveredRoom discovered)
    {
        var room = discovered.Room;
        var signature = BuildLanRowSignature(room, discovered.LastSeenUtc, discovered.LatencyMs);
        var presentation = BuildLanPresentation(room, discovered.LastSeenUtc, discovered.LatencyMs);
        var row = new LanRowItem(room, presentation, signature);
        var item = new ListViewItem(presentation.Title)
        {
            Tag = row,
            ImageIndex = 0
        };
        for (var i = 1; i < LanSubItemCount; i++)
            item.SubItems.Add(string.Empty);
        ApplyLanPresentation(item, presentation);
        return item;
    }

    private void UpdateRoomRows(
        IReadOnlyList<LanDiscoveredRoom> rooms,
        List<int> changedRowIndexes)
    {
        for (var i = 0; i < rooms.Count; i++)
        {
            var item = rooms[i];
            var key = RoomKey(item.Room);
            if (!_rowsByKey.TryGetValue(key, out var listItem))
                continue;

            var signature = BuildLanRowSignature(item.Room, item.LastSeenUtc, item.LatencyMs);
            if (listItem.Tag is LanRowItem existing &&
                string.Equals(existing.Signature, signature, StringComparison.Ordinal))
            {
                continue;
            }

            var presentation = BuildLanPresentation(item.Room, item.LastSeenUtc, item.LatencyMs);
            if (listItem.Tag is LanRowItem row)
            {
                row.Room = item.Room;
                row.Presentation = presentation;
                row.Signature = signature;
            }
            else
            {
                listItem.Tag = new LanRowItem(item.Room, presentation, signature);
            }
            ApplyLanPresentation(listItem, presentation);
            changedRowIndexes.Add(i);
        }
    }

    private static string BuildLanRowSignature(
        LanRoom room,
        DateTimeOffset lastSeenUtc,
        int? latencyMs)
    {
        var presence = room.Presence;
        return $"{room.Host}\n{room.Id}\n{room.Label}\n{room.GamePort}\n" +
               $"{presence.Level}\n{presence.Mode}\n{presence.CurrentPlayers}\n{presence.MaxPlayers}\n" +
               $"{presence.TickRate}\n{presence.PasswordRequired}\n{presence.PlayersKnown}\n" +
               $"{presence.SpectatorAllowed}\n{lastSeenUtc.UtcTicks}\n{latencyMs}";
    }

    private static ServerRowPresentation BuildLanPresentation(
        LanRoom room,
        DateTimeOffset lastSeenUtc,
        int? latencyMs)
    {
        var presence = room.Presence;
        var badges = new List<ServerBadge>();
        if (!room.IsDirectJoinable)
        {
            badges.Add(new ServerBadge(Loc.T("不可直连"), ServerBadgeTone.Danger));
        }
        else if (presence.IsFull)
        {
            badges.Add(new ServerBadge(Loc.T("已满"), ServerBadgeTone.Warning));
        }
        else if (presence.PlayersKnown)
        {
            badges.Add(new ServerBadge(Loc.T("可加入"), ServerBadgeTone.Success));
        }
        else
        {
            badges.Add(new ServerBadge(Loc.T("可直连"), ServerBadgeTone.Accent));
        }

        if (presence.PasswordRequired)
            badges.Add(new ServerBadge(Loc.T("密码"), ServerBadgeTone.Warning));
        if (presence.SpectatorAllowed)
            badges.Add(new ServerBadge(Loc.T("可旁观"), ServerBadgeTone.Muted));

        var modeLine = MapCatalog.ModeDisplayName(presence.Mode);
        if (presence != LanRoomPresence.Unknown &&
            ServerRefreshRate.GetDisplayHertz(presence.TickRate) is int hertz)
        {
            modeLine = $"{modeLine} · {Loc.F("{0} Hz", hertz)}";
        }

        var latency = ServerLatencyPresentation.Format(latencyMs);
        string playersPrimary;
        string playersSecondary;
        if (presence.PlayersKnown)
        {
            playersPrimary = presence.MaxPlayers > 0
                ? $"{presence.CurrentPlayers}/{presence.MaxPlayers}"
                : presence.CurrentPlayers.ToString();
            playersSecondary = string.Empty;
        }
        else
        {
            playersPrimary = presence.MaxPlayers > 0
                ? $"—/{presence.MaxPlayers}"
                : "—";
            playersSecondary = Loc.T("人数未知");
        }

        return new ServerRowPresentation
        {
            MapPath = presence.Level,
            Title = room.Label,
            Subtitle = $"{room.Host}:{room.GamePort} · " +
                       Loc.F("最后确认 {0:HH:mm:ss}", lastSeenUtc.LocalDateTime),
            MapName = MapCatalog.DisplayName(presence.Level),
            ModeLine = modeLine,
            Badges = badges,
            PlayersPrimary = playersPrimary,
            PlayersSecondary = playersSecondary,
            LatencyText = latency.Text,
            LatencyTone = latency.Tone
        };
    }

    private static void ApplyLanPresentation(ListViewItem item, ServerRowPresentation presentation)
    {
        while (item.SubItems.Count < LanSubItemCount)
            item.SubItems.Add(string.Empty);

        SetLanCell(
            item,
            0,
            string.IsNullOrEmpty(presentation.Subtitle)
                ? presentation.Title
                : $"{presentation.Title} — {presentation.Subtitle}");
        SetLanCell(
            item,
            1,
            string.IsNullOrEmpty(presentation.ModeLine)
                ? presentation.MapName
                : $"{presentation.MapName} · {presentation.ModeLine}");
        SetLanCell(item, 2, string.Join(", ", presentation.Badges.Select(b => b.Text)));
        SetLanCell(
            item,
            3,
            string.IsNullOrEmpty(presentation.PlayersSecondary)
                ? presentation.PlayersPrimary
                : $"{presentation.PlayersPrimary} · {presentation.PlayersSecondary}");
        SetLanCell(item, 4, presentation.LatencyText);
    }

    private static void SetLanCell(ListViewItem item, int index, string text)
    {
        if (index >= item.SubItems.Count ||
            string.Equals(item.SubItems[index].Text, text, StringComparison.Ordinal))
        {
            return;
        }

        item.SubItems[index].Text = text;
    }

    private static string RoomKey(LanRoom room) => $"{room.Host}|{room.Id}";

    private string? SelectedRoomKey()
    {
        if (_list.SelectedItems.Count == 0 ||
            _list.SelectedItems[0].Tag is not LanRowItem row)
        {
            return null;
        }
        return RoomKey(row.Room);
    }

    private LanRoom? SelectedRoom => _list.SelectedItems.Count > 0
        ? (_list.SelectedItems[0].Tag as LanRowItem)?.Room
        : null;

    private async Task JoinSelectedLanRoomAsync()
    {
        var room = SelectedRoom;
        if (room is null)
            return;

        if (!room.IsDirectJoinable)
        {
            UiMessageBox.Show(View, Loc.T("该房间当前不可直接加入。"), Loc.T("局域网房间"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!Host.RuntimeSupportsLanMode)
        {
            UiMessageBox.Show(View,
                Loc.T("当前 Tonga.dll 不支持 LAN 运行时模式。请使用随启动器分发的 Tonga.dll，或重启游戏后重试。"),
                Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var password = UiPrompt.Text(View, Loc.T("局域网房间密码"),
            Loc.T("输入加入密码（无密码可留空）："), password: true);
        if (password is null)
            return;

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            LanRuntimeMode.ArmClient(Host.Paths, room.Id, room.Host, room.GamePort);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not arm the LAN runtime session: " + ex.Message);
            if (!View.IsDisposed)
            {
                UiMessageBox.Show(View, Loc.T("无法准备 LAN 运行时模式，请重试。"),
                    Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return;
        }

        try
        {
            await Host.SendRconAsync(
                RconCommands.Client(room.Host.ToString(), room.GamePort, spectator: false, password),
                Host.Lifetime);
            Host.Log.Info($"LAN join command sent for room {room.Id} ({room.Host}:{room.GamePort}).");
            Host.Log.Info("LAN runtime mode armed for the client join.");
            SetStatus("已发送局域网加入命令，等待游戏响应。");
            Host.Navigate(PageIds.Console);
        }
        catch (Exception ex)
        {
            try { LanRuntimeMode.Clear(Host.Paths); } catch { }
            Host.Log.Error("Could not send the LAN join command: " + ex.Message);
            if (!View.IsDisposed)
            {
                UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                    Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void CopySelectedShareCode()
    {
        var room = SelectedRoom;
        if (room is null)
            return;

        try
        {
            Clipboard.SetText(room.ShareCode);
            SetStatus("已复制查房码: {0}", room.ShareCode);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
            SetStatus("复制查房码失败，请稍后重试。");
        }
    }

    private void UpdateJoinButton()
    {
        if (_joinButton is null)
            return;

        var room = SelectedRoom;
        _joinButton.Enabled = room is not null && room.IsDirectJoinable;
        if (_copyCodeButton is not null)
            _copyCodeButton.Enabled = room is not null;
    }

    private void UpdateButtons()
    {
        if (_listenButton is null || _adapterCombo is null)
            return;

        var hasAdapter = _adapterCombo.SelectedItem is LanAdapterItem;
        var running = _browser is not null;
        _listenButton.Enabled = hasAdapter && !_adapterLoading;
        _manualButton.Enabled = hasAdapter && !_adapterLoading;
        _adapterCombo.Enabled = !running && !_adapterLoading;
        _refreshButton.Enabled = !running && !_adapterLoading;
        UpdateJoinButton();
    }

    private void UpdateListenButtonText()
    {
        if (_listenButton is null)
            return;

        var source = _browser is not null ? "停止发现" : "开始发现";
        _listenButton.Tag = source;
        _listenButton.Text = Loc.T(source);
    }

    private void UpdateColumnHeaders()
    {
        if (_list is null)
            return;

        var count = Math.Min(_list.Columns.Count, LanColumnHeaderSources.Length);
        for (var i = 0; i < count; i++)
            _list.Columns[i].Text = Loc.T(LanColumnHeaderSources[i]);
    }

    private void SetStatus(string source, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        RefreshStatusText();
    }

    private void RefreshStatusText()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;

        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
    }
}
