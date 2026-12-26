using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// The small shared surface feature pages may use. MainForm implements it;
/// pages never reach into another page's controls or fields.
/// </summary>
internal interface ILauncherHost
{
    AppPaths Paths { get; }
    LauncherSettings Settings { get; }
    LauncherRoomProfile RoomProfile { get; }
    ServerSettingsProfile ServerSettingsProfile { get; }
    TongaConfig Config { get; }
    LauncherLog Log { get; }
    TongaApiClient Api { get; }
    CancellationToken Lifetime { get; }
    bool IsFeatureUiShown { get; }
    bool IsRconAuthenticated { get; }
    bool RuntimeSupportsLanMode { get; }
    Control UiRoot { get; }
    MapModeOptions MapOptions { get; }
    DirectoryStatus DirectoryStatus { get; }
    HostRoomSession RoomSession { get; }
    JoinedRoomSession JoinedRoom { get; }
    LanJoinedRoomSession LanJoinedRoom { get; }
    LanRoomSession LanSession { get; }
    RconRoomRoster RoomRoster { get; }
    RuntimeSettingsSnapshot? RuntimeSettings { get; }
    RuntimeConsoleFeedback? RuntimeConsoleFeedback { get; }

    void PrepareBotBehaviorSession(string instanceDirectory);
    Task<bool> EnsureRuntimeAsync();
    Task SendRconAsync(JsonObject command, CancellationToken cancellationToken = default);
    Task<HostStartResult> StartHostAsync(HostSettings host, ServerSettingsProfile rules, Action? beforeServer = null);
    Task ApplyServerRulesAsync(ServerSettingsProfile rules);
    Task LeaveJoinedRoomAsync();
    void Navigate(string pageId);
    void SaveRoomProfile(LauncherRoomProfile profile);
    void SaveServerSettingsProfile(ServerSettingsProfile profile);
}
