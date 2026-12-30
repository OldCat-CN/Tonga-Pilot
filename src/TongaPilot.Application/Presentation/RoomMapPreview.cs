using TongaPilot.Core;

namespace TongaPilot.Application.Presentation;

public enum RoomMapPreviewPhase
{
    Preview,
    Loading,
    Current
}

public sealed record RoomMapPreviewResolution(
    string? Level,
    string? Mode,
    RoomMapPreviewPhase Phase)
{
    public bool HasMap => !string.IsNullOrWhiteSpace(Level);
}

/// <summary>
/// A room control preview follows the room's committed target map. Runtime
/// clientstate is only used to confirm that the target has loaded; lobby values
/// such as FrontEnd must never replace the target before the map starts.
/// </summary>
public static class RoomMapPreview
{
    public static RoomMapPreviewResolution Resolve(
        HostSettings? target,
        bool hasActiveRoom,
        string? observedLevel)
    {
        if (target is null || string.IsNullOrWhiteSpace(target.Level))
            return new RoomMapPreviewResolution(null, target?.Mode, RoomMapPreviewPhase.Preview);

        var phase = !hasActiveRoom
            ? RoomMapPreviewPhase.Preview
            : SameMap(target.Level, observedLevel)
                ? RoomMapPreviewPhase.Current
                : RoomMapPreviewPhase.Loading;
        return new RoomMapPreviewResolution(target.Level, target.Mode, phase);
    }

    /// <summary>
    /// The LAN directory must advertise the room's committed target while the
    /// host is still loading. Runtime state only confirms the target and must
    /// never replace the Offer with a lobby/front-end level.
    /// </summary>
    public static RoomMapPreviewResolution ResolveLanBroadcast(
        HostSettings? committedTarget,
        string? observedLevel) =>
        Resolve(committedTarget, hasActiveRoom: true, observedLevel);

    public static bool SameMap(string? targetLevel, string? observedLevel)
    {
        if (string.IsNullOrWhiteSpace(targetLevel) || string.IsNullOrWhiteSpace(observedLevel))
            return false;
        var target = BattlefieldMapCatalog.ResolveSelection(targetLevel);
        var observed = BattlefieldMapCatalog.ResolveSelection(observedLevel);
        return target is not null && observed is not null &&
               string.Equals(target, observed, StringComparison.OrdinalIgnoreCase);
    }
}
