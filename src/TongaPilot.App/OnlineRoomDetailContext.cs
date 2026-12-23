using System;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Shared navigation target between the online room list and the read-only
/// room detail page. Kept outside both pages so they never reference each
/// other's controls.
/// </summary>
internal sealed class OnlineRoomDetailContext
{
    public ServerInfo? Current { get; private set; }

    public void Select(ServerInfo server)
    {
        Current = server ?? throw new ArgumentNullException(nameof(server));
    }

    public void Clear() => Current = null;
}
