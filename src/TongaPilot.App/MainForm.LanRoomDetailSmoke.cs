using System;
using System.Linq;
using System.Net;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    /// <summary>
    /// Offline probe for the LAN detail page: both languages build without a
    /// live LAN browser, the page requires a list selection and the joined
    /// state drives the leave button without opening host-only features.
    /// </summary>
    private void VerifyLanRoomDetailPage()
    {
        var originalLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            if (!LanNetworkAdapter.TryCreate("lan-detail-probe", "LAN detail probe",
                    IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), 1, out var adapter) ||
                adapter is null)
            {
                throw new InvalidOperationException("The LAN detail smoke adapter could not be created.");
            }

            foreach (var language in new[] { LauncherLocalization.SimplifiedChinese, LauncherLocalization.English })
            {
                LauncherLocalization.SetLanguage(language);
                var presence = new LanRoomPresence(
                    "Levels/MP/MP_Rotterdam/MP_Rotterdam",
                    "Conquest0",
                    5,
                    64,
                    60,
                    PasswordRequired: true,
                    PlayersKnown: true,
                    SpectatorAllowed: true);
                var room = new LanRoom(
                    IPAddress.Parse("192.168.10.20"),
                    "ABCDEF012345",
                    "LAN detail probe room",
                    LanWire.GamePort,
                    presence);
                var context = new LanRoomDetailContext();
                using var page = new LanRoomDetailPage(this, context);
                using var view = page.View;

                if (page.CanEnter(out _))
                    throw new InvalidOperationException("The LAN detail page must require a selected room.");

                context.Select(adapter, new LanDiscoveredRoom(room, DateTimeOffset.UtcNow) { LatencyMs = 24 });
                if (!page.CanEnter(out _))
                    throw new InvalidOperationException("The LAN detail page rejected a selected room.");

                UiLocalization.Apply(view);
                page.RefreshLanguage();
                var controls = RoomControlDescendants(view).OfType<Control>().ToArray();
                var texts = controls.Select(control => control.Text).Where(text => text.Length > 0).ToArray();
                if (!texts.Contains(Loc.T("局域网房间详情")) ||
                    !texts.Contains(room.Label) ||
                    !texts.Contains(room.ShareCode) ||
                    !texts.Contains(Loc.T("允许旁观")) ||
                    !texts.Any(text => text.Contains("24 ms", StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException(
                        "The LAN detail page did not render the selected room's broadcast metadata.");
                }

                var buttons = controls.OfType<Button>().ToArray();
                var join = buttons.SingleOrDefault(button => button.Text == Loc.T("加入房间"));
                var exit = buttons.SingleOrDefault(button => button.Text == Loc.T("退出房间"));
                if (join is null || exit is null || !join.Enabled || exit.Enabled)
                    throw new InvalidOperationException("The LAN detail page join/leave controls are not in their initial state.");

                _lanJoinedRoom.BeginJoining(room);
                if (exit.Enabled)
                    throw new InvalidOperationException("The LAN detail page enabled leaving while the join is pending.");
                _lanJoinedRoom.MarkJoinRequested();
                if (!exit.Enabled)
                    throw new InvalidOperationException("The LAN detail page did not enable leaving after the join request.");
                _lanJoinedRoom.BeginLeaving();
                if (exit.Enabled)
                    throw new InvalidOperationException("The LAN detail page kept leaving enabled while leaving.");
                _lanJoinedRoom.Clear();
                if (!join.Enabled)
                    throw new InvalidOperationException("The LAN detail page did not restore joining after leaving.");
            }
        }
        finally
        {
            _lanJoinedRoom.Clear();
            LauncherLocalization.SetLanguage(originalLanguage);
        }
    }
}
