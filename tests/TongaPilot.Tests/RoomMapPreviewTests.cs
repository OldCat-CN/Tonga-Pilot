using TongaPilot.Application.Presentation;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task RoomMapPreviewResolutionTests()
    {
        const string bunker = "Live/Bunker/Levels/MP/MP_Bunker/MP_Bunker";
        const string arras = "Levels/MP/MP_Arras/MP_Arras";
        var target = new HostSettings { Level = bunker, Mode = "Breakthrough0" };

        var loading = RoomMapPreview.Resolve(target, hasActiveRoom: true, observedLevel: "FrontEnd");
        Check(loading.Level == bunker && loading.Mode == "Breakthrough0",
            "an active room must keep its committed target map and mode while loading");
        Check(loading.Phase == RoomMapPreviewPhase.Loading,
            "lobby FrontEnd state must not confirm an active room target");

        var confirmed = RoomMapPreview.Resolve(target, hasActiveRoom: true, observedLevel: "MP_Bunker");
        Check(confirmed.Phase == RoomMapPreviewPhase.Current && confirmed.Level == bunker,
            "a normalized runtime map matching the target must confirm the current map");

        var switching = RoomMapPreview.Resolve(target, hasActiveRoom: true, observedLevel: arras);
        Check(switching.Phase == RoomMapPreviewPhase.Loading && switching.Level == bunker,
            "a previous real map must not replace the newly committed target while it loads");

        var lanLoading = RoomMapPreview.ResolveLanBroadcast(target, "FrontEnd/Conquest0");
        Check(lanLoading.Level == bunker && lanLoading.Mode == "Breakthrough0" &&
              lanLoading.Phase == RoomMapPreviewPhase.Loading,
            "a LAN Offer must advertise the committed target map and mode while the host is loading");

        var setup = RoomMapPreview.Resolve(target, hasActiveRoom: false, observedLevel: "FrontEnd");
        Check(setup.Phase == RoomMapPreviewPhase.Preview && setup.Level == bunker,
            "room setup must preview its draft without using runtime state");

        var absent = RoomMapPreview.Resolve(null, hasActiveRoom: true, observedLevel: "FrontEnd");
        Check(absent.Phase == RoomMapPreviewPhase.Preview && !absent.HasMap,
            "an absent target must not fabricate a map preview");

        Check(!RoomMapPreview.SameMap("FrontEnd", bunker) &&
              !RoomMapPreview.SameMap(bunker, null) &&
              RoomMapPreview.SameMap(bunker, "MP_Bunker"),
            "map confirmation must require two recognized, equivalent map identifiers");
        return Task.CompletedTask;
    }
}
