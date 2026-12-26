using System;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed record LanRoomDetailSnapshot(
    LanNetworkAdapter Adapter,
    LanDiscoveredRoom Discovered);

/// <summary>
/// Shared navigation target between the LAN room list and the read-only LAN
/// room detail page. Kept outside both pages so they never reference each
/// other's controls.
/// </summary>
internal sealed class LanRoomDetailContext
{
    public LanRoomDetailSnapshot? Current { get; private set; }

    public void Select(LanNetworkAdapter adapter, LanDiscoveredRoom discovered)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(discovered);
        Current = new LanRoomDetailSnapshot(adapter, discovered);
    }

    public void Refresh(LanDiscoveredRoom discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        var current = Current;
        if (current is null ||
            !string.Equals(current.Discovered.Room.Id, discovered.Room.Id, StringComparison.OrdinalIgnoreCase) ||
            !current.Discovered.Room.Host.Equals(discovered.Room.Host))
        {
            return;
        }

        Current = current with { Discovered = discovered };
    }

    public void Clear() => Current = null;
}
