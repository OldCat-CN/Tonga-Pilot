using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// ComboBox display item shared by the LAN host and LAN browse pages.
/// </summary>
internal sealed class LanAdapterItem
{
    public LanAdapterItem(LanNetworkAdapter adapter) => Adapter = adapter;

    public LanNetworkAdapter Adapter { get; }

    public override string ToString()
    {
        var suffix = Adapter.IsVirtual ? "  " + Loc.T("（虚拟网卡）") : string.Empty;
        return Adapter.DisplayName + suffix;
    }
}
