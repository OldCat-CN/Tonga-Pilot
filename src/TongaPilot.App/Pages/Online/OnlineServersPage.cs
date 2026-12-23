using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Online room list. Owns its directory state, auto-refresh timer and link
/// handling. It publishes map/mode suggestions through the neutral hub and
/// never references LAN pages.
/// </summary>
internal sealed class OnlineServersPage : AppPage, ITongaLinkHandler, IOnlineDirectoryController
{
    private const int ServerSubItemCount = 6;
    private const int LatencyTimeoutMs = HostLatencyProbe.DefaultTimeoutMs;
    private const int LatencyCacheSeconds = 30;
    private const string LoadingCaptionSource = "正在加载房间目录...";
    private static readonly string[] ServerColumnHeaderSources =
    {
        "房间", "地图 / 模式", "状态", "玩家", "延迟", "NAT"
    };

    private readonly List<ServerInfo> _servers = new();
    private readonly System.Windows.Forms.Timer _autoRefreshTimer = new() { Interval = 30000 };
    private readonly System.Windows.Forms.Timer _filterTimer = new() { Interval = 200 };
    private readonly System.Windows.Forms.Timer _latencyTimer = new() { Interval = 1000 };
    private readonly HostLatencyProbe _latencyProbe = new();
    private readonly Dictionary<string, OnlineLatencyResult> _latencyResults = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _latencyInFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _latencyLifetime = new();
    private UiTextBox _filterBox = null!;
    private CheckBox _autoRefreshCheck = null!;
    private Button _refreshButton = null!;
    private HudRichListView _serverList = null!;
    private Label _detailLabel = null!;
    private Label _countLabel = null!;
    private Label _directoryStatusLabel = null!;
    private Button _joinButton = null!;
    private Button _spectateButton = null!;
    private Button _copyLinkButton = null!;
    private Button _openLinkButton = null!;
    private HudLoadingView _loadingView = null!;
    private RoomListPager _pager = null!;
    private int _refreshInFlight;
    private int _visibleServerCount;
    private bool _languageDirty;
    private bool _updatingServerList;
    private bool _directoryLoaded;
    private bool _needsRefresh = true;
    private bool _disposed;

    public OnlineServersPage(ILauncherHost host)
        : base(PageIds.OnlineList, "在线房间列表", host)
    {
        BuildUi();
        _autoRefreshTimer.Tick += AutoRefreshTimer_Tick;
        _filterTimer.Tick += FilterTimer_Tick;
        _latencyTimer.Tick += LatencyTimer_Tick;
        View.HandleCreated += (_, _) => ApplyServerListLayout();
        _serverList.HandleCreated += (_, _) => ApplyServerListLayout();
        _serverList.ClientSizeChanged += (_, _) => ApplyServerListLayout();
        ApplyServerListLayout();
        _latencyTimer.Start();
    }

    public bool IsBusy => Volatile.Read(ref _refreshInFlight) != 0;

    public event EventHandler? BusyChanged;

    public override void BindFromSettings()
    {
        _autoRefreshCheck.Checked = Host.Settings.AutoRefresh;
        _autoRefreshTimer.Enabled = Host.Settings.AutoRefresh;
        if (SyncPageSizeFromSettings() && _servers.Count > 0)
            ApplyServerFilter(revealSelection: false, resetPage: true);
    }

    public override void SaveToSettings()
    {
        Host.Settings.AutoRefresh = _autoRefreshCheck.Checked;
        Host.Settings.RoomListPageSize = _pager.PageSize;
    }

    public override void OnActivated()
    {
        if (_languageDirty)
            RefreshServerListLanguage();
        ScheduleVisibleLatencyProbes();
        if (SyncPageSizeFromSettings() && _servers.Count > 0)
            ApplyServerFilter(revealSelection: false, resetPage: true);
        EnsureDirectoryLoaded();
    }

    private bool SyncPageSizeFromSettings()
    {
        var size = LauncherSettings.NormalizeRoomListPageSize(Host.Settings.RoomListPageSize);
        if (_pager.PageSize == size)
            return false;
        _pager.SetPageSize(size);
        return true;
    }

    private void EnsureDirectoryLoaded()
    {
        if (_disposed)
            return;
        if (!_directoryLoaded || _needsRefresh)
            _ = RefreshAsync(userInitiated: false);
    }

    private void ScheduleVisibleLatencyProbes()
    {
        if (_disposed)
            return;

        try
        {
            var root = Host.UiRoot;
            if (!root.IsHandleCreated)
            {
                QueueVisibleLatencyProbes();
                return;
            }

            // Queue the probes after the switch frame so page navigation does
            // not start network work and row updates in the same message.
            root.BeginInvoke((Action)(() =>
            {
                if (!_disposed)
                    QueueVisibleLatencyProbes();
            }));
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    public override void RefreshLanguage()
    {
        UpdateServerColumnHeaders();
        RefreshDirectoryStatusText();
        if (_loadingView is not null && !_loadingView.IsDisposed)
            _loadingView.Caption = Loc.T(LoadingCaptionSource);
        _pager?.RefreshLanguage();
        if (View.Visible && Host.IsFeatureUiShown)
            RefreshServerListLanguage();
        else
            _languageDirty = true;
    }

    public override void OnDpiChanged() => ApplyServerListLayout();

    public override void Dispose()
    {
        _disposed = true;
        _loadingView?.Stop();
        _autoRefreshTimer.Stop();
        _autoRefreshTimer.Dispose();
        _filterTimer.Stop();
        _filterTimer.Dispose();
        _latencyTimer.Stop();
        _latencyTimer.Dispose();
        _latencyLifetime.Cancel();
        _latencyLifetime.Dispose();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        // Loading is lazy: unlock only marks the directory stale. The first
        // activation shows the page and its loading animation, then refreshes.
        _needsRefresh = true;
        if (!granted)
            HideLoadingView();
    }

    private void AutoRefreshTimer_Tick(object? sender, EventArgs e)
    {
        if (!Host.IsFeatureUiShown || !_autoRefreshCheck.Checked)
            return;
        if (!View.Visible)
        {
            // Never rebuild the list while the user is on another page. The
            // next activation picks the pending refresh up.
            _needsRefresh = true;
            return;
        }

        _ = RefreshAsync(userInitiated: false);
    }

    private void FilterTimer_Tick(object? sender, EventArgs e)
    {
        _filterTimer.Stop();
        ApplyServerFilter(revealSelection: true, resetPage: true);
    }

    private void LatencyTimer_Tick(object? sender, EventArgs e)
    {
        if (_disposed || !Host.IsFeatureUiShown || !View.Visible)
            return;
        QueueVisibleLatencyProbes();
    }

    public async Task RefreshAsync(bool userInitiated)
    {
        if (Interlocked.Exchange(ref _refreshInFlight, 1) != 0)
            return;

        NotifyBusyChanged();
        _refreshButton.Enabled = false;
        var showLoading = !_directoryLoaded;
        if (showLoading)
            ShowLoadingView();
        SetDirectoryStatus("目录: 正在加载...");
        try
        {
            var result = await Host.Api.GetServersAsync(
                Math.Clamp(Host.Settings.MaxPages, 1, TongaApiClient.DefaultMaxPages),
                TongaApiClient.DefaultPageSize,
                Host.Lifetime);

            // The page is already visible with the loading animation while the
            // directory request runs. Yield once more before building rows so
            // that animation actually paints before the synchronous list work.
            if (showLoading)
                await Task.Yield();
            if (View.IsDisposed)
                return;

            _servers.Clear();
            _servers.AddRange(result.Servers);
            PublishServerOptions(result.Servers);
            ApplyServerFilter(revealSelection: false);
            _directoryLoaded = true;
            _needsRefresh = false;

            Host.DirectoryStatus.RoomCount = _servers.Count;
            SetDirectoryStatus("目录: {0} 个房间 / {1} 页{2}", _servers.Count, result.PagesLoaded,
                result.Partial ? Loc.T("（部分）") : string.Empty);
            Host.Log.Info($"Server directory refreshed: {_servers.Count} rooms, {result.PagesLoaded} page(s)" +
                          (result.Partial ? ", partial" : string.Empty) + ".");

            if (result.Partial)
            {
                Host.Log.Warn(result.Error ?? "The directory returned a partial result.");
                if (userInitiated)
                {
                    UiMessageBox.Show(View,
                        Loc.T("房间目录只加载了一部分。"),
                        Loc.T("房间目录"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        catch (OperationCanceledException) when (Host.Lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Host.DirectoryStatus.RoomCount = _servers.Count;
            SetDirectoryStatus("目录: 加载失败");
            Host.Log.Error("Could not load the server directory: " + ex.Message);
            if (userInitiated)
            {
                UiMessageBox.Show(View, Loc.T("加载房间目录失败，请稍后重试。"),
                    Loc.T("房间目录"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshInFlight, 0);
            if (!View.IsDisposed)
            {
                HideLoadingView();
                _refreshButton.Enabled = true;
                NotifyBusyChanged();
            }
        }
    }

    private void ShowLoadingView()
    {
        if (_loadingView is null || _loadingView.IsDisposed)
            return;
        _loadingView.Caption = Loc.T(LoadingCaptionSource);
        _loadingView.SetActive(true);
        _loadingView.Visible = true;
        _loadingView.BringToFront();
        if (_serverList.Visible)
            _serverList.Visible = false;
    }

    private void HideLoadingView()
    {
        if (_loadingView is null || _loadingView.IsDisposed)
            return;
        _loadingView.SetActive(false);
        if (_loadingView.Visible)
            _loadingView.Visible = false;
        if (_serverList is not null && !_serverList.IsDisposed && !_serverList.Visible)
            _serverList.Visible = true;
    }

    private void NotifyBusyChanged()
    {
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PublishServerOptions(IEnumerable<ServerInfo> servers)
    {
        foreach (var server in servers)
        {
            if (!string.IsNullOrWhiteSpace(server.MapName))
                Host.MapOptions.SuggestMap(server.MapName);
            if (!string.IsNullOrWhiteSpace(server.GameMode) &&
                !string.Equals(server.GameMode, "0", StringComparison.Ordinal))
            {
                Host.MapOptions.SuggestMode(server.GameMode);
            }
        }
    }

    private void SetDirectoryStatus(string source, params object?[] args)
    {
        Host.DirectoryStatus.Set(source, args);
        RefreshDirectoryStatusText();
    }

    private void RefreshDirectoryStatusText()
    {
        if (_directoryStatusLabel is null || _directoryStatusLabel.IsDisposed)
            return;
        _directoryStatusLabel.Tag = null;
        _directoryStatusLabel.Text = Host.DirectoryStatus.Text;
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 6)
        };
        _refreshButton = UiFactory.MakeSmallButton("刷新目录");
        _refreshButton.Click += async (_, _) => await RefreshAsync(userInitiated: true);

        _filterBox = new UiTextBox
        {
            Width = 310,
            HintText = "筛选：名称 / 房间号 / 地图 / 模式 / 地区",
            Margin = new Padding(8, 4, 4, 4)
        };
        _filterBox.TextChanged += (_, _) =>
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        };

        _autoRefreshCheck = new UiCheckBox
        {
            Text = "自动刷新（30 秒）",
            AutoSize = true,
            Margin = new Padding(8, 6, 4, 0)
        };
        _autoRefreshCheck.CheckedChanged += (_, _) =>
        {
            Host.Settings.AutoRefresh = _autoRefreshCheck.Checked;
            _autoRefreshTimer.Enabled = _autoRefreshCheck.Checked;
        };

        _countLabel = new Label
        {
            Text = "未加载",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(12, 6, 0, 0)
        };
        _directoryStatusLabel = new Label
        {
            Text = "目录: 未加载",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(12, 6, 0, 0)
        };

        toolbar.Controls.Add(_refreshButton);
        toolbar.Controls.Add(new Label { Text = "筛选:", AutoSize = true, Margin = new Padding(8, 6, 0, 0) });
        toolbar.Controls.Add(_filterBox);
        toolbar.Controls.Add(_autoRefreshCheck);
        toolbar.Controls.Add(_countLabel);
        toolbar.Controls.Add(_directoryStatusLabel);
        UiTheme.CenterFlowChildren(toolbar);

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

        _serverList = new HudRichListView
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
        for (var i = 0; i < ServerColumnHeaderSources.Length; i++)
        {
            _serverList.Columns.Add(
                Loc.T(ServerColumnHeaderSources[i]),
                120,
                HorizontalAlignment.Left);
        }
        _serverList.PaintItem = e => ServerListPainter.PaintItem(e, PresentationOf(e.Item));
        _serverList.PaintSubItem = e => ServerListPainter.PaintSubItem(e, PresentationOf(e.Item));
        _serverList.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingServerList)
                UpdateSelectedServerUi();
        };
        _serverList.DoubleClick += async (_, _) => await JoinSelectedServerAsync(false);

        _pager = new RoomListPager
        {
            Margin = new Padding(0, 0, 0, 6)
        };
        _pager.PageChanged += (_, _) => ApplyServerFilter(revealSelection: true);
        _pager.PageSizeChanged += (_, _) =>
        {
            Host.Settings.RoomListPageSize = _pager.PageSize;
            ApplyServerFilter(revealSelection: true, resetPage: true);
        };

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0, 8, 0, 0)
        };
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var detailCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 5, 8, 5),
            Margin = new Padding(0, 0, 0, 4),
            CardColor = UiTheme.PanelSurface,
            BorderColor = UiTheme.CardBorder
        };
        _detailLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Text = "选择一个房间查看详情。双击房间即可加入。",
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            BorderStyle = BorderStyle.None,
            TextAlign = ContentAlignment.MiddleLeft
        };
        detailCard.Controls.Add(_detailLabel);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 2, 0, 0)
        };
        _joinButton = UiFactory.MakeSmallButton("加入选定房间");
        _joinButton.Click += async (_, _) => await JoinSelectedServerAsync(false);
        _spectateButton = UiFactory.MakeSmallButton("以旁观者加入");
        _spectateButton.Click += async (_, _) => await JoinSelectedServerAsync(true);
        _copyLinkButton = UiFactory.MakeSmallButton("复制 tonga:// 链接");
        _copyLinkButton.Click += (_, _) => CopySelectedLink();
        _openLinkButton = UiFactory.MakeSmallButton("打开 TONGA 链接...");
        _openLinkButton.Click += async (_, _) => await OpenLinkPromptAsync();
        _joinButton.Enabled = false;
        _spectateButton.Enabled = false;
        _copyLinkButton.Enabled = false;
        buttons.Controls.Add(_joinButton);
        buttons.Controls.Add(_spectateButton);
        buttons.Controls.Add(_copyLinkButton);
        buttons.Controls.Add(_openLinkButton);

        bottom.Controls.Add(_pager, 0, 0);
        bottom.Controls.Add(detailCard, 0, 1);
        bottom.Controls.Add(buttons, 0, 2);

        _loadingView = new HudLoadingView
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Visible = false
        };
        listHost.Controls.Add(_serverList, 0, 0);
        listHost.Controls.Add(_loadingView, 0, 0);

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(listHost, 0, 1);
        layout.Controls.Add(bottom, 0, 2);
        View.Controls.Add(layout);
    }

    private void UpdateServerColumnHeaders()
    {
        if (_serverList is null || _serverList.IsDisposed)
            return;

        var count = Math.Min(_serverList.Columns.Count, ServerColumnHeaderSources.Length);
        for (var i = 0; i < count; i++)
            _serverList.Columns[i].Text = Loc.T(ServerColumnHeaderSources[i]);
    }

    private void ApplyServerListLayout()
    {
        if (_serverList is null || _serverList.IsDisposed)
            return;
        ServerListPainter.ApplyListLayout(_serverList);
    }

    private static ServerRowPresentation? PresentationOf(ListViewItem? item)
        => (item?.Tag as ServerRowItem)?.Presentation;

    private sealed class ServerRowItem
    {
        public ServerRowItem(ServerInfo server, ServerRowPresentation presentation)
        {
            Server = server;
            Presentation = presentation;
        }

        public ServerInfo Server { get; set; }
        public ServerRowPresentation Presentation { get; set; }
    }

    private readonly record struct OnlineLatencyResult(int? RoundTripMilliseconds, DateTimeOffset MeasuredAt);

    private void ApplyServerFilter(bool revealSelection, bool resetPage = false)
    {
        if (View.IsDisposed || _serverList is null)
            return;

        _filterTimer.Stop();

        var selectedId = SelectedServer?.Id;
        var topId = TopVisibleServerId();
        var query = _filterBox.Text.Trim();
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var visible = new List<ServerInfo>();
        foreach (var server in _servers)
        {
            if (Matches(server, tokens))
                visible.Add(server);
        }

        _visibleServerCount = visible.Count;
        _pager.SetState(resetPage ? 0 : _pager.PageIndex, visible.Count);
        var pageStart = _pager.PageIndex * _pager.PageSize;
        var pageCount = Math.Min(_pager.PageSize, Math.Max(0, visible.Count - pageStart));

        var sameOrder = _serverList.Items.Count == pageCount;
        if (sameOrder)
        {
            for (var i = 0; i < pageCount; i++)
            {
                var server = visible[pageStart + i];
                if (_serverList.Items[i].Tag is not ServerRowItem row || row.Server.Id != server.Id)
                {
                    sameOrder = false;
                    break;
                }
            }
        }

        _updatingServerList = true;
        try
        {
            _serverList.BeginUpdate();
            try
            {
                if (sameOrder)
                {
                    for (var i = 0; i < pageCount; i++)
                        UpdateServerRow(_serverList.Items[i], visible[pageStart + i]);
                }
                else
                {
                    _serverList.Items.Clear();
                    for (var i = 0; i < pageCount; i++)
                    {
                        var server = visible[pageStart + i];
                        var item = CreateServerItem(server);
                        _serverList.Items.Add(item);
                        if (selectedId is not null && server.Id == selectedId)
                            item.Selected = true;
                    }
                }

                _countLabel.Text = Loc.F("显示 {0} / {1} 个房间", visible.Count, _servers.Count);
            }
            finally
            {
                _serverList.EndUpdate();
            }

            _serverList.Invalidate();

            if (!sameOrder)
            {
                if (revealSelection && _serverList.SelectedItems.Count > 0)
                    _serverList.SelectedItems[0].EnsureVisible();
                else if (!revealSelection && topId is not null)
                    RestoreTopItem(topId.Value);
            }
        }
        finally
        {
            _updatingServerList = false;
        }

        _languageDirty = false;
        UpdateSelectedServerUi();
        QueueVisibleLatencyProbes();
    }

    private (string Text, ServerBadgeTone Tone) GetLatencyDisplay(ServerInfo server)
    {
        if (HostLatencyProbe.TryParseHost(server.EndpointIp, out var key, out _) &&
            _latencyResults.TryGetValue(key, out var result))
        {
            return ServerLatencyPresentation.Format(result.RoundTripMilliseconds);
        }

        return ServerLatencyPresentation.Format(null);
    }

    private void QueueVisibleLatencyProbes()
    {
        if (_disposed || !Host.IsFeatureUiShown || !View.Visible ||
            _serverList is null || _serverList.IsDisposed || _serverList.Items.Count == 0 ||
            _serverList.ClientSize.Height <= 0)
        {
            return;
        }

        ListViewItem? top;
        try
        {
            top = _serverList.TopItem;
        }
        catch (InvalidOperationException)
        {
            return;
        }
        if (top is null)
            return;

        var start = Math.Max(0, top.Index);
        var count = _serverList.Items.Count;
        var lastVisible = _serverList.GetItemAt(0, _serverList.ClientSize.Height - 1);
        var end = Math.Min(count - 1, lastVisible?.Index ?? count - 1);
        if (end < start)
            end = start;

        var now = DateTimeOffset.UtcNow;
        for (var i = start; i <= end; i++)
        {
            if (_serverList.Items[i].Tag is ServerRowItem row)
                QueueLatencyProbe(row.Server, now);
        }
    }

    private void QueueLatencyProbe(ServerInfo server, DateTimeOffset now)
    {
        if (!HostLatencyProbe.TryParseHost(server.EndpointIp, out var key, out var address) ||
            address is null ||
            _latencyInFlight.Contains(key))
        {
            return;
        }

        if (_latencyResults.TryGetValue(key, out var cached) &&
            now - cached.MeasuredAt < TimeSpan.FromSeconds(LatencyCacheSeconds))
        {
            return;
        }

        _latencyInFlight.Add(key);
        _ = MeasureLatencyAsync(key, address);
    }

    private async Task MeasureLatencyAsync(string key, IPAddress address)
    {
        var token = _latencyLifetime.Token;
        int? milliseconds = null;
        try
        {
            milliseconds = await _latencyProbe.MeasureAsync(address, LatencyTimeoutMs, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (!_disposed)
                Host.Log.Warn("Online latency probe failed: " + ex.Message);
        }
        finally
        {
            _latencyInFlight.Remove(key);
        }

        if (_disposed || token.IsCancellationRequested || View.IsDisposed)
            return;

        _latencyResults[key] = new OnlineLatencyResult(milliseconds, DateTimeOffset.UtcNow);
        RefreshLatencyRows(key);
    }

    private void RefreshLatencyRows(string key)
    {
        if (_disposed || _serverList is null || _serverList.IsDisposed)
            return;

        var changed = false;
        _serverList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _serverList.Items)
            {
                if (item.Tag is not ServerRowItem row)
                    continue;
                if (!HostLatencyProbe.TryParseHost(row.Server.EndpointIp, out var rowKey, out _) ||
                    !string.Equals(rowKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var presentation = BuildServerPresentation(row.Server);
                row.Presentation = presentation;
                ApplyServerPresentation(item, presentation);
                changed = true;
            }
        }
        finally
        {
            _serverList.EndUpdate();
        }

        if (changed)
            _serverList.Invalidate();
    }

    private ListViewItem CreateServerItem(ServerInfo server)
    {
        var row = new ServerRowItem(server, BuildServerPresentation(server));
        var item = new ListViewItem(row.Presentation.Title)
        {
            Tag = row,
            ImageIndex = 0
        };
        for (var i = 1; i < ServerSubItemCount; i++)
            item.SubItems.Add(string.Empty);
        ApplyServerPresentation(item, row.Presentation);
        return item;
    }

    private void UpdateServerRow(ListViewItem item, ServerInfo server)
    {
        var presentation = BuildServerPresentation(server);
        var row = item.Tag as ServerRowItem;
        if (row is null)
        {
            row = new ServerRowItem(server, presentation);
            item.Tag = row;
            item.ImageIndex = 0;
        }
        else
        {
            row.Server = server;
            row.Presentation = presentation;
            item.Tag = row;
        }

        ApplyServerPresentation(item, presentation);
    }

    private ServerRowPresentation BuildServerPresentation(ServerInfo server)
    {
        var location = string.IsNullOrWhiteSpace(server.Region) ? server.Country : server.Region;
        var subtitle = string.IsNullOrWhiteSpace(location)
            ? $"#{server.Id}"
            : $"{Loc.T("地区")}: {location} · #{server.Id}";
        var title = string.IsNullOrWhiteSpace(server.Name) ? $"#{server.Id}" : server.Name;
        var full = server.MaxPlayers > 0 && server.CurrentPlayers >= server.MaxPlayers;
        var badges = new List<ServerBadge>
        {
            new(
                Loc.T(full ? "已满" : "可加入"),
                full ? ServerBadgeTone.Warning : ServerBadgeTone.Success)
        };
        if (server.Password)
            badges.Add(new ServerBadge(Loc.T("密码"), ServerBadgeTone.Warning));
        if (server.IsModded)
            badges.Add(new ServerBadge(Loc.T("Mod"), ServerBadgeTone.Accent));
        if (server.NeedSameMods)
            badges.Add(new ServerBadge(Loc.T("需相同Mod"), ServerBadgeTone.Warning));
        if (server.IsProxied)
            badges.Add(new ServerBadge(Loc.T("代理"), ServerBadgeTone.Muted));

        var modeLine = MapCatalog.ModeDisplayName(server.GameMode);
        if (ServerRefreshRate.GetDisplayHertz(server.TickRate) is int hertz)
            modeLine = $"{modeLine} · {Loc.F("{0} Hz", hertz)}";

        var latency = GetLatencyDisplay(server);
        var playersPrimary = server.MaxPlayers > 0
            ? $"{server.CurrentPlayers}/{server.MaxPlayers}"
            : server.CurrentPlayers.ToString();
        var playerDetails = new List<string>();
        if (server.BotCount > 0)
            playerDetails.Add(Loc.F("Bot {0}", server.BotCount));
        if (server.CurrentSpectators > 0)
            playerDetails.Add($"{Loc.T("旁观")} {server.CurrentSpectators}");

        return new ServerRowPresentation
        {
            MapPath = server.MapName,
            Title = title,
            Subtitle = subtitle,
            MapName = MapCatalog.DisplayName(server.MapName),
            ModeLine = modeLine,
            Badges = badges,
            PlayersPrimary = playersPrimary,
            PlayersSecondary = string.Join(" · ", playerDetails),
            LatencyText = latency.Text,
            LatencyTone = latency.Tone,
            NatType = server.NatType
        };
    }

    private static void ApplyServerPresentation(ListViewItem item, ServerRowPresentation presentation)
    {
        while (item.SubItems.Count < ServerSubItemCount)
            item.SubItems.Add(string.Empty);

        SetServerCell(
            item,
            0,
            string.IsNullOrEmpty(presentation.Subtitle)
                ? presentation.Title
                : $"{presentation.Title} — {presentation.Subtitle}");
        SetServerCell(
            item,
            1,
            string.IsNullOrEmpty(presentation.ModeLine)
                ? presentation.MapName
                : $"{presentation.MapName} · {presentation.ModeLine}");
        SetServerCell(item, 2, string.Join(", ", presentation.Badges.Select(b => b.Text)));
        SetServerCell(
            item,
            3,
            string.IsNullOrEmpty(presentation.PlayersSecondary)
                ? presentation.PlayersPrimary
                : $"{presentation.PlayersPrimary} · {presentation.PlayersSecondary}");
        SetServerCell(item, 4, presentation.LatencyText);
        SetServerCell(
            item,
            5,
            presentation.NatType is int natType and >= 0 and <= 3
                ? natType.ToString()
                : ServerLatencyPresentation.Missing);
    }

    private static void SetServerCell(ListViewItem item, int index, string text)
    {
        if (index >= item.SubItems.Count ||
            string.Equals(item.SubItems[index].Text, text, StringComparison.Ordinal))
        {
            return;
        }

        item.SubItems[index].Text = text;
    }

    private int? TopVisibleServerId()
    {
        if (_serverList is null || _serverList.Items.Count == 0)
            return null;
        try
        {
            return (_serverList.TopItem?.Tag as ServerRowItem)?.Server.Id;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void RestoreTopItem(int serverId)
    {
        if (!_serverList.IsHandleCreated)
            return;

        foreach (ListViewItem item in _serverList.Items)
        {
            if (item.Tag is not ServerRowItem row || row.Server.Id != serverId)
                continue;

            try
            {
                _serverList.TopItem = item;
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }
    }

    private void RefreshServerListLanguage()
    {
        if (View.IsDisposed || _serverList is null)
            return;

        UpdateServerColumnHeaders();
        if (!Host.IsFeatureUiShown || _servers.Count == 0)
        {
            _languageDirty = false;
            UpdateSelectedServerUi();
            return;
        }

        _serverList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _serverList.Items)
            {
                if (item.Tag is not ServerRowItem row)
                    continue;

                var presentation = BuildServerPresentation(row.Server);
                row.Presentation = presentation;
                ApplyServerPresentation(item, presentation);
            }

            _countLabel.Text = Loc.F(
                "显示 {0} / {1} 个房间",
                _visibleServerCount,
                _servers.Count);
        }
        finally
        {
            _serverList.EndUpdate();
        }

        _serverList.Invalidate();
        _languageDirty = false;
        UpdateSelectedServerUi();
    }

    private static int EndpointPort(ServerInfo server) => server.EndpointPort;

    private static bool Matches(ServerInfo server, string[] tokens)
    {
        if (tokens.Length == 0)
            return true;

        var haystack = string.Join('\n',
            server.Id.ToString(),
            server.Name,
            server.MapName,
            MapCatalog.DisplayName(server.MapName),
            MapCatalog.ModeDisplayName(server.GameMode),
            server.GameMode,
            server.Region,
            server.Country,
            server.Host);
        foreach (var token in tokens)
        {
            if (!haystack.Contains(token, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private ServerInfo? SelectedServer
    {
        get
        {
            if (_serverList.SelectedItems.Count == 0)
                return null;
            return (_serverList.SelectedItems[0].Tag as ServerRowItem)?.Server;
        }
    }

    private void UpdateSelectedServerUi()
    {
        if (_detailLabel is null)
            return;

        var server = SelectedServer;
        if (server is null)
        {
            _detailLabel.Text = Loc.T("选择一个房间查看详情。双击房间即可加入。");
            _joinButton.Enabled = false;
            _spectateButton.Enabled = false;
            _copyLinkButton.Enabled = false;
            return;
        }

        _joinButton.Enabled = true;
        _spectateButton.Enabled = true;
        _copyLinkButton.Enabled = true;
        var location = string.IsNullOrWhiteSpace(server.Region) ? server.Country : server.Region;
        var refreshRateText = ServerRefreshRate.GetDisplayHertz(server.TickRate) is int hertz
            ? Loc.F("{0} Hz", hertz)
            : ServerLatencyPresentation.Missing;
        _detailLabel.Text = Loc.F(
            "房间 #{0} — {1}\n地图: {2} ({3})  |  模式: {4}  |  人数: {5}/{6}  |  旁观: {7}  |  Bot: {8}  |  刷新率: {9}  |  密码: {10}  |  地区: {11}  |  Mod: {12}  |  地址: {13}:{14}",
            server.Id, server.Name,
            MapCatalog.DisplayName(server.MapName), server.MapName, MapCatalog.ModeDisplayName(server.GameMode),
            server.CurrentPlayers, server.MaxPlayers, server.CurrentSpectators,
            server.BotCount, refreshRateText, Loc.T(server.Password ? "是" : "否"),
            location, Loc.T(server.IsModded ? "是" : "否"),
            server.EndpointIp, server.EndpointPort);
    }

    private async Task JoinSelectedServerAsync(bool spectator)
    {
        var server = SelectedServer;
        if (server is null)
            return;

        var password = string.Empty;
        if (server.Password)
        {
            var prompt = UiPrompt.Text(View, Loc.T("服务器密码"),
                Loc.F("房间 #{0} 需要密码。请输入服务器密码：", server.Id), password: true);
            if (prompt is null)
                return;
            password = prompt;
        }

        if (UiMessageBox.Show(View,
                (spectator ? Loc.T("以旁观者加入房间？") : Loc.T("加入房间？")) +
                $"\n\n#{server.Id} {server.Name}",
                Loc.T("确认加入"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await JoinServerAsync(server, spectator, password);
    }

    private async Task JoinServerAsync(ServerInfo server, bool spectator, string password)
    {
        var target = server;
        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            try
            {
                target = await Host.Api.GetServerAsync(server.Id, Host.Lifetime) ?? server;
            }
            catch (Exception ex)
            {
                Host.Log.Warn($"Could not refresh room #{server.Id} details: {ex.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            UiMessageBox.Show(View, Loc.F("房间 #{0} 当前不可用。", server.Id),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            var command = RconCommands.Client(target.EndpointIp, target.EndpointPort, spectator, password);
            await Host.SendRconAsync(command, Host.Lifetime);
            Host.Log.Info($"Join command sent for room #{target.Id} ({target.EndpointIp}:{target.EndpointPort}), " +
                          $"spectator={spectator}.");
            Host.Navigate(PageIds.Console);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the join command: " + ex.Message);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public async Task HandleLinkAsync(TongaLink link)
    {
        if (View.IsDisposed)
            return;
        Host.Log.Info($"TONGA link received: room #{link.RoomId}, spectator={link.Spectator}.");
        SetDirectoryStatus("目录: 正在解析链接...");

        ServerInfo? server;
        try
        {
            server = await Host.Api.GetServerAsync(link.RoomId, Host.Lifetime);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not resolve the TONGA link: " + ex.Message);
            SetDirectoryStatus("目录: 链接解析失败");
            UiMessageBox.Show(View,
                Loc.T("无法打开链接，请检查网络后重试。"),
                Loc.T("打开 TONGA 链接"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (server is null)
        {
            Host.Log.Warn($"Room #{link.RoomId} was not found in the TONGA directory.");
            SetDirectoryStatus("目录: 房间未找到");
            UiMessageBox.Show(View,
                Loc.F("房间 #{0} 当前不可用。", link.RoomId),
                Loc.T("打开 TONGA 链接"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var password = string.Empty;
        if (server.Password)
        {
            var prompt = UiPrompt.Text(View, Loc.T("服务器密码"),
                Loc.F("房间 #{0} 需要密码。请输入服务器密码：", server.Id), password: true);
            if (prompt is null)
                return;
            password = prompt;
        }

        var confirm = UiMessageBox.Show(View,
            (link.Spectator ? Loc.T("以旁观者加入房间？") : Loc.T("加入房间？")) +
            $"\n\n#{server.Id} {server.Name}",
            Loc.T("打开 TONGA 链接"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes)
            return;

        SetDirectoryStatus("目录: 已解析房间 #{0}", server.Id);
        await JoinServerAsync(server, link.Spectator, password);
    }

    public async Task OpenLinkPromptAsync()
    {
        var initial = string.Empty;
        try
        {
            if (Clipboard.ContainsText())
            {
                var clip = Clipboard.GetText().Trim();
                if (clip.StartsWith("tonga://", StringComparison.OrdinalIgnoreCase))
                    initial = clip;
            }
        }
        catch
        {
        }

        var text = UiPrompt.Text(View, Loc.T("打开 TONGA 链接"),
            Loc.T("请输入 TONGA 房间链接："), initial);
        if (text is null)
            return;
        if (!TongaUri.TryParse(text, out var link))
        {
            UiMessageBox.Show(View, Loc.T("链接格式无效。"), Loc.T("打开 TONGA 链接"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await HandleLinkAsync(link);
    }

    private void CopySelectedLink()
    {
        var server = SelectedServer;
        if (server is null)
            return;

        var link = TongaUri.Format(server.Id);
        try
        {
            Clipboard.SetText(link);
            Host.Log.Info($"Copied tonga:// link for room #{server.Id}.");
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
        }
    }
}
